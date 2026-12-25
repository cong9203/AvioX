using Avalonia.Media;
using AvioX.App.Services;
using SkiaSharp;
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
    public void BundledStaticInterV41FontsExistWithDistinctWeightsVietnameseGlyphsAndTnum()
    {
        string assetsDir = ResolveAssetsDirectory();
        string fontsDir = Path.Combine(assetsDir, "Fonts");
        Assert.True(Directory.Exists(fontsDir), $"Expected bundled fonts directory to exist: {fontsDir}");

        (string FileName, int ExpectedWeight)[] expectedWeights =
        [
            ("Inter-Regular.ttf", 400),
            ("Inter-Medium.ttf", 500),
            ("Inter-SemiBold.ttf", 600),
            ("Inter-Bold.ttf", 700)
        ];

        // Ensure legacy CFF .otf weights are removed so only static TrueType .ttf files are bundled.
        Assert.Empty(Directory.GetFiles(fontsDir, "Inter-*.otf"));

        string vietnameseSample = "ệươắđỆƯƠẮĐ";
        HashSet<int> observedWeights = [];

        foreach ((string fileName, int expectedWeight) in expectedWeights)
        {
            string fullPath = Path.Combine(fontsDir, fileName);
            Assert.True(File.Exists(fullPath), $"Expected Inter font file: {fullPath}");
            Assert.True(new FileInfo(fullPath).Length > 100_000, $"Inter font file unexpectedly small: {fullPath}");

            using SKTypeface? typeface = SKTypeface.FromFile(fullPath);
            Assert.NotNull(typeface);
            Assert.Equal("Inter", typeface.FamilyName);
            Assert.Equal(expectedWeight, typeface.FontWeight);
            observedWeights.Add(typeface.FontWeight);

            // Verify TrueType 'glyf' table is present (confirming static TrueType .ttf, not CFF .otf).
            byte[]? glyf = typeface.GetTableData(0x676C7966); // 'glyf'
            Assert.NotNull(glyf);
            Assert.True(glyf.Length > 0);

            foreach (char ch in vietnameseSample)
            {
                ushort glyph = typeface.GetGlyph(ch);
                Assert.True(glyph != 0, $"Missing Vietnamese glyph '{ch}' in {fileName}.");
            }

            // Verify GSUB table exists and contains OpenType 'tnum' tag
            byte[]? gsub = typeface.GetTableData(0x47535542); // 'GSUB'
            Assert.NotNull(gsub);
            string gsubAscii = System.Text.Encoding.ASCII.GetString(gsub);
            Assert.Contains("tnum", gsubAscii, StringComparison.Ordinal);
        }

        Assert.Equal(4, observedWeights.Count);
    }

    [Fact]
    public void AvaloniaFontsInterPackageIsRemovedFromBuildAndOutput()
    {
        string assetsDir = ResolveAssetsDirectory();
        string repoRoot = Path.GetFullPath(Path.Combine(assetsDir, "..", "..", ".."));

        string packagesProps = File.ReadAllText(Path.Combine(repoRoot, "Directory.Packages.props"));
        string appCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "AvioX.App.csproj"));

        Assert.DoesNotContain("Avalonia.Fonts.Inter", packagesProps, StringComparison.Ordinal);
        Assert.DoesNotContain("Avalonia.Fonts.Inter", appCsproj, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(AppContext.BaseDirectory, "Avalonia.Fonts.Inter.dll"));
    }

    [Fact]
    public void ThirdPartyNoticesAreEmbeddedAndReadable()
    {
        string text = ThirdPartyNoticesLoader.Load();
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.Contains("Inter", text, StringComparison.Ordinal);
        Assert.Contains("SIL Open Font License", text, StringComparison.Ordinal);
        Assert.Contains("libmpv", text, StringComparison.Ordinal);
        Assert.Contains("Velopack", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyInnoSetupScriptIsRemovedAndVersionIs026WithAvioXAssemblyName()
    {
        string assetsDir = ResolveAssetsDirectory();
        string repoRoot = Path.GetFullPath(Path.Combine(assetsDir, "..", "..", ".."));

        Assert.False(File.Exists(Path.Combine(repoRoot, "packaging", "AvioX.iss")));

        string propsPath = Path.Combine(repoRoot, "Directory.Build.props");
        string propsText = File.ReadAllText(propsPath);
        Assert.Contains("<Version>0.4.1</Version>", propsText, StringComparison.Ordinal);

        string appCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "AvioX.App.csproj"));
        Assert.Contains("<AssemblyName>AvioX</AssemblyName>", appCsproj, StringComparison.Ordinal);
        Assert.Contains("<RootNamespace>AvioX.App</RootNamespace>", appCsproj, StringComparison.Ordinal);
    }

    [Fact]
    public void IdleOpenVideoButtonIncludesFolderOpenIconInheritingButtonForeground()
    {
        string assetsDir = ResolveAssetsDirectory();
        string repoRoot = Path.GetFullPath(Path.Combine(assetsDir, "..", "..", ".."));
        string mainWindowAxaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml"));

        int buttonStart = mainWindowAxaml.IndexOf("x:Name=\"IdleOpenVideoButton\"", StringComparison.Ordinal);
        Assert.True(buttonStart >= 0, "Could not locate IdleOpenVideoButton in MainWindow.axaml.");

        int buttonEnd = mainWindowAxaml.IndexOf("</Button>", buttonStart, StringComparison.Ordinal);
        Assert.True(buttonEnd > buttonStart, "Could not locate IdleOpenVideoButton closing tag.");

        string buttonMarkup = mainWindowAxaml[buttonStart..buttonEnd];
        Assert.Contains("Classes=\"primary-action\"", buttonMarkup, StringComparison.Ordinal);
        Assert.Contains("<dsControls:AvioIcon", buttonMarkup, StringComparison.Ordinal);
        Assert.Contains("Kind=\"FolderOpen\"", buttonMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("Foreground=", buttonMarkup, StringComparison.Ordinal);
        Assert.Contains("Open Video (Ctrl+O)", buttonMarkup, StringComparison.Ordinal);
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
