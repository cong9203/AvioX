namespace AvioX.Core.Controllers;

public readonly record struct ThumbnailDisplaySize(int Width, int Height);

public static class ThumbnailLayoutCalculator
{
    public const int DefaultWidth = 192;
    public const int DefaultHeight = 108;
    public const int MinDimension = 64;
    public const int MaxPortraitWidth = 120;
    public const int MaxPortraitHeight = 144;

    public static (int Width, int Height) ApplyRotation(int width, int height, int rotationDegrees)
    {
        if (width <= 0 || height <= 0)
        {
            return (0, 0);
        }

        int normalized = ((rotationDegrees % 360) + 360) % 360;
        return normalized is 90 or 270
            ? (height, width)
            : (width, height);
    }

    public static ThumbnailDisplaySize CalculateDisplaySize(int sourceWidth, int sourceHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            return new ThumbnailDisplaySize(DefaultWidth, DefaultHeight);
        }

        double aspect = (double)sourceWidth / sourceHeight;
        if (double.IsNaN(aspect) || double.IsInfinity(aspect) || aspect <= 0.0)
        {
            return new ThumbnailDisplaySize(DefaultWidth, DefaultHeight);
        }

        if (aspect >= 1.0)
        {
            double defaultAspect = (double)DefaultWidth / DefaultHeight;
            if (aspect >= defaultAspect)
            {
                int width = DefaultWidth;
                int height = Math.Clamp(RoundToEven(DefaultWidth / aspect), MinDimension, DefaultHeight);
                return new ThumbnailDisplaySize(width, height);
            }
            else
            {
                int height = DefaultHeight;
                int width = Math.Clamp(RoundToEven(DefaultHeight * aspect), MinDimension, DefaultWidth);
                return new ThumbnailDisplaySize(width, height);
            }
        }
        else
        {
            int height = MaxPortraitHeight;
            int width = Math.Clamp(RoundToEven(MaxPortraitHeight * aspect), MinDimension, MaxPortraitWidth);
            return new ThumbnailDisplaySize(width, height);
        }
    }

    public static double CalculatePopupLeft(
        double anchorX,
        double popupWidth,
        double viewportWidth,
        double edgeMargin = 0.0)
    {
        double safeMargin = double.IsNaN(edgeMargin) || double.IsInfinity(edgeMargin)
            ? 0.0
            : Math.Max(0.0, edgeMargin);
        double safePopupWidth = double.IsNaN(popupWidth) || double.IsInfinity(popupWidth)
            ? 0.0
            : Math.Max(0.0, popupWidth);
        double safeViewportWidth = double.IsNaN(viewportWidth) || double.IsInfinity(viewportWidth)
            ? 0.0
            : Math.Max(0.0, viewportWidth);
        double safeAnchor = double.IsNaN(anchorX) || double.IsInfinity(anchorX)
            ? safeMargin
            : anchorX;

        double maxLeft = Math.Max(safeMargin, safeViewportWidth - safePopupWidth - safeMargin);
        double desired = safeAnchor - (safePopupWidth / 2.0);
        return Math.Clamp(desired, safeMargin, maxLeft);
    }

    private static int RoundToEven(double value)
    {
        int rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        if ((rounded & 1) != 0)
        {
            rounded++;
        }

        return rounded;
    }
}
