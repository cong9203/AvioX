using Avalonia.Media;
using Xunit;

namespace AvioX.Tests;

public sealed class AppAssetsTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly int[] ExpectedFileIconSizes = [16, 24, 32, 48, 64, 128, 256];

    [Fact]
    public void DualAppIconAssetsExistAndAreNonEmpty()
    {
        string assetsDir = ResolveAssetsDirectory();

        foreach (string fileName in new[] { "app.png", "app.ico", "app-glyph.png", "app-file.ico" })
        {
            string fullPath = Path.Combine(assetsDir, fileName);
            Assert.True(File.Exists(fullPath), $"Expected asset file to exist: {fullPath}");
            Assert.True(new FileInfo(fullPath).Length > 0, $"Expected asset file to be non-empty: {fullPath}");
        }
    }

    [Fact]
    public void AppFileIcoContainsValidMultiResolutionTransparentPngFrames()
    {
        string icoPath = Path.Combine(ResolveAssetsDirectory(), "app-file.ico");
        byte[] data = File.ReadAllBytes(icoPath);

        Assert.True(data.Length >= 6, "ICO file is smaller than ICONDIR header.");

        using MemoryStream stream = new(data);
        using BinaryReader reader = new(stream);

        ushort reserved = reader.ReadUInt16();
        ushort type = reader.ReadUInt16();
        ushort count = reader.ReadUInt16();

        Assert.Equal((ushort)0, reserved);
        Assert.Equal((ushort)1, type);
        Assert.Equal((ushort)ExpectedFileIconSizes.Length, count);

        int[] actualSizes = new int[count];
        for (int i = 0; i < count; i++)
        {
            byte widthByte = reader.ReadByte();
            byte heightByte = reader.ReadByte();
            _ = reader.ReadByte(); // colorCount
            _ = reader.ReadByte(); // reserved
            _ = reader.ReadUInt16(); // planes
            ushort bitCount = reader.ReadUInt16();
            uint bytesInRes = reader.ReadUInt32();
            uint imageOffset = reader.ReadUInt32();

            int width = widthByte == 0 ? 256 : widthByte;
            int height = heightByte == 0 ? 256 : heightByte;
            Assert.Equal(width, height);
            Assert.Equal((ushort)32, bitCount);
            Assert.True(bytesInRes >= (uint)PngSignature.Length);
            Assert.True(imageOffset + bytesInRes <= (uint)data.Length);

            ReadOnlySpan<byte> frameHeader = data.AsSpan((int)imageOffset, PngSignature.Length);
            Assert.True(frameHeader.SequenceEqual(PngSignature), $"Frame {width}x{height} is not PNG-encoded.");

            actualSizes[i] = width;
        }

        Assert.Equal(ExpectedFileIconSizes, actualSizes);
    }

    [Fact]
    public void BundledFontsDirectoryIsRemovedInFavorOfAvaloniaFontsInter()
    {
        string assetsDir = ResolveAssetsDirectory();
        string fontsDir = Path.Combine(assetsDir, "Fonts");
        Assert.False(
            Directory.Exists(fontsDir) && Directory.GetFiles(fontsDir, "*.ttf").Length > 0,
            $"Expected no manually bundled .ttf files in '{fontsDir}' when using Avalonia.Fonts.Inter.");
    }

    [Fact]
    public void NoLegacyFontReferencesRemainInSourceOrTests()
    {
        string assetsDir = ResolveAssetsDirectory();
        string repoRoot = Path.GetFullPath(Path.Combine(assetsDir, "..", "..", ".."));
        string legacyFontName = "jak" + "arta";
        string legacyDisplayKey = "Display" + "FontFamily";

        foreach (string folder in new[] { "src", "tests" })
        {
            string root = Path.Combine(repoRoot, folder);
            foreach (string file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file);
                if (!ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".axaml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string content = File.ReadAllText(file);
                Assert.DoesNotContain(legacyFontName, content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(legacyDisplayKey, content, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void AvaloniaFontsInterAssemblyProvidesInterFontResources()
    {
        string? interPath = Directory.GetFiles(AppContext.BaseDirectory, "Avalonia.Fonts.Inter.dll").FirstOrDefault();
        Assert.False(string.IsNullOrEmpty(interPath), "Expected Avalonia.Fonts.Inter.dll in test output directory.");

        System.Reflection.Assembly loadedInter = System.Reflection.Assembly.LoadFrom(interPath);
        Assert.Contains("!AvaloniaResources", loadedInter.GetManifestResourceNames());
    }

    [Fact]
    public void LegacyInnoSetupScriptIsRemovedAndVersionIs020()
    {
        string assetsDir = ResolveAssetsDirectory();
        string repoRoot = Path.GetFullPath(Path.Combine(assetsDir, "..", "..", ".."));

        Assert.False(File.Exists(Path.Combine(repoRoot, "packaging", "AvioX.iss")));

        string propsPath = Path.Combine(repoRoot, "Directory.Build.props");
        string propsText = File.ReadAllText(propsPath);
        Assert.Contains("<Version>0.2.0</Version>", propsText, StringComparison.Ordinal);
    }

    [Fact]
    public void AvaloniaFontFeaturesParsesTabularNumeralsTag()
    {
        FontFeatureCollection features = FontFeatureCollection.Parse("+tnum");
        FontFeature feature = Assert.Single(features);
        Assert.Equal("tnum", feature.Tag);
        Assert.Equal(1, feature.Value);
    }

    private static string ResolveAssetsDirectory()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AvioX.sln")))
            {
                return Path.Combine(current.FullName, "src", "AvioX.App", "Assets");
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate AvioX.sln upward from '{AppContext.BaseDirectory}'.");
    }
}
