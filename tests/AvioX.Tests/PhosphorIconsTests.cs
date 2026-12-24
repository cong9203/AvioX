using Avalonia.Media;
using AvioX.App.DesignSystem.Controls;
using Xunit;

namespace AvioX.Tests;

public sealed class PhosphorIconsTests
{
    [Fact]
    public void EveryAvioIconKindHasValidOfficialPhosphorPathDataThatParsesInAvalonia()
    {
        AvioIconKind[] allKinds = Enum.GetValues<AvioIconKind>();
        Assert.NotEmpty(allKinds);

        foreach (AvioIconKind kind in allKinds)
        {
            string pathData = PhosphorIconPaths.GetPathData(kind);

            Assert.False(string.IsNullOrWhiteSpace(pathData), $"Missing Phosphor path data for {kind}.");
            Assert.StartsWith("M", pathData, StringComparison.Ordinal);
            Assert.True(pathData.Length >= 32, $"Unexpectedly short SVG path data for {kind}.");

            // Exercise Avalonia 12's exact PathMarkupParser on every official Phosphor Bold/Fill path.
            PathGeometry parsed = PathGeometry.Parse(pathData);
            Assert.NotNull(parsed.Figures);
            Assert.NotEmpty(parsed.Figures);
        }
    }

    [Fact]
    public void ActiveStateFillVariantsHaveDistinctGeometryFromBoldInactiveDefaults()
    {
        Assert.NotEqual(
            PhosphorIconPaths.GetPathData(AvioIconKind.PushPin),
            PhosphorIconPaths.GetPathData(AvioIconKind.PushPinFill));
        Assert.NotEqual(
            PhosphorIconPaths.GetPathData(AvioIconKind.Queue),
            PhosphorIconPaths.GetPathData(AvioIconKind.QueueFill));
        Assert.NotEqual(
            PhosphorIconPaths.GetPathData(AvioIconKind.Shuffle),
            PhosphorIconPaths.GetPathData(AvioIconKind.ShuffleFill));
        Assert.NotEqual(
            PhosphorIconPaths.GetPathData(AvioIconKind.Repeat),
            PhosphorIconPaths.GetPathData(AvioIconKind.RepeatFill));
        Assert.NotEqual(
            PhosphorIconPaths.GetPathData(AvioIconKind.RepeatFill),
            PhosphorIconPaths.GetPathData(AvioIconKind.RepeatOnceFill));
    }

    [Fact]
    public void PopoverTabIconsResolveDistinctValidOfficialPhosphorGeometries()
    {
        AvioIconKind[] popoverTabIcons =
        [
            AvioIconKind.ClosedCaptioning,
            AvioIconKind.PlusMinus,
            AvioIconKind.Swatches,
            AvioIconKind.Headphones,
            AvioIconKind.Gauge,
            AvioIconKind.MonitorPlay
        ];

        HashSet<string> uniquePaths = new(StringComparer.Ordinal);
        foreach (AvioIconKind kind in popoverTabIcons)
        {
            string pathData = PhosphorIconPaths.GetPathData(kind);
            Assert.True(uniquePaths.Add(pathData), $"Duplicate Phosphor path data detected for {kind}.");
            Assert.False(string.IsNullOrWhiteSpace(pathData), $"Missing Phosphor path data for {kind}.");
            Assert.StartsWith("M", pathData, StringComparison.Ordinal);
            Assert.True(pathData.Length >= 32, $"Unexpectedly short SVG path data for {kind}.");

            PathGeometry parsed = PathGeometry.Parse(pathData);
            Assert.NotNull(parsed.Figures);
            Assert.NotEmpty(parsed.Figures);
        }
    }
}
