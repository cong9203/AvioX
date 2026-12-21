using Avalonia.Media;
using Xunit;

namespace AvioX.Tests;

public sealed class AppAssetsTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly int[] ExpectedFileIconSizes = [16, 24, 32, 48, 64, 128, 256];
    private static readonly string[] ExpectedFontFiles =
    [
        "Inter-Regular.ttf",
        "Inter-Medium.ttf",
        "Inter-SemiBold.ttf",
        "Inter-Bold.ttf"
    ];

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
    public void BundledStaticFontsExistAndHaveValidSfntHeaders()
    {
        string fontsDir = Path.Combine(ResolveAssetsDirectory(), "Fonts");

        foreach (string fontFile in ExpectedFontFiles)
        {
            string fullPath = Path.Combine(fontsDir, fontFile);
            Assert.True(File.Exists(fullPath), $"Expected bundled font file to exist: {fullPath}");

            byte[] header = new byte[4];
            using FileStream stream = File.OpenRead(fullPath);
            int read = stream.Read(header, 0, header.Length);
            Assert.Equal(4, read);

            bool isTrueType = header[0] == 0x00 && header[1] == 0x01 && header[2] == 0x00 && header[3] == 0x00;
            bool isOpenType = header[0] == 'O' && header[1] == 'T' && header[2] == 'T' && header[3] == 'O';
            Assert.True(isTrueType || isOpenType, $"Font file '{fontFile}' does not have a valid TrueType/OpenType header.");
        }
    }

    [Fact]
    public void PlusJakartaSansFontFilesAndReferencesAreRemoved()
    {
        string assetsDir = ResolveAssetsDirectory();
        string fontsDir = Path.Combine(assetsDir, "Fonts");
        string repoRoot = Path.GetFullPath(Path.Combine(assetsDir, "..", "..", ".."));

        string[] allFonts = Directory.GetFiles(fontsDir, "*.ttf");
        Assert.DoesNotContain(allFonts, f => Path.GetFileName(f).Contains("PlusJakartaSans", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ExpectedFontFiles.Length, allFonts.Length);

        string srcRoot = Path.Combine(repoRoot, "src");
        foreach (string file in Directory.EnumerateFiles(srcRoot, "*.*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(file);
            if (!ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".axaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string content = File.ReadAllText(file);
            Assert.DoesNotContain("PlusJakartaSans", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Plus Jakarta Sans", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DisplayFontFamily", content, StringComparison.Ordinal);
        }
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
