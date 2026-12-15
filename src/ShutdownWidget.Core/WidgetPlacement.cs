using System;

namespace ShutdownWidget.Core;

public static class WidgetPlacement
{
    public const double ExpandedWidth = 420;
    public const double ExpandedHeight = 540;
    public const double CardWidth = 360;
    public const double CardHeight = 480;
    public const double MiniWindowSize = 128;
    public const double MiniCircleSize = 96;
    public const double MiniCircleInset = 16;
    public const double MiniDragThreshold = 4;

    public static double CardInsetX => (ExpandedWidth - CardWidth) / 2.0;

    public static double CardInsetY => (ExpandedHeight - CardHeight) / 2.0;

    public static (double Left, double Top) DefaultAnchor(double workAreaRight, double workAreaTop)
    {
        return (workAreaRight - ExpandedWidth + 16, workAreaTop - 18);
    }

    public static (double Left, double Top) MiniWindowFromAnchor(double anchorLeft, double anchorTop)
    {
        return (anchorLeft + CardInsetX - MiniCircleInset, anchorTop + CardInsetY - MiniCircleInset);
    }

    public static (double Left, double Top) AnchorFromMiniWindow(double miniLeft, double miniTop)
    {
        return (miniLeft - CardInsetX + MiniCircleInset, miniTop - CardInsetY + MiniCircleInset);
    }

    public static (double Left, double Top) ClampExpanded(
        double left, double top, double virtualLeft, double virtualTop, double virtualRight, double virtualBottom)
    {
        return (
            Clamp(left, virtualLeft - ExpandedWidth + 120, Math.Max(virtualLeft - ExpandedWidth + 120, virtualRight - 120)),
            Clamp(top, virtualTop - 30, Math.Max(virtualTop - 30, virtualBottom - 120)));
    }

    public static (double Left, double Top) ClampExpandedVisible(
        double left, double top, double virtualLeft, double virtualTop, double virtualRight, double virtualBottom)
    {
        return (
            Clamp(left, virtualLeft - CardInsetX, Math.Max(virtualLeft - CardInsetX, virtualRight - ExpandedWidth + CardInsetX)),
            Clamp(top, virtualTop - CardInsetY, Math.Max(virtualTop - CardInsetY, virtualBottom - ExpandedHeight + CardInsetY)));
    }

    public static (double Left, double Top) ClampMini(
        double left, double top, double virtualLeft, double virtualTop, double virtualRight, double virtualBottom)
    {
        return (
            Clamp(left, virtualLeft, Math.Max(virtualLeft, virtualRight - MiniWindowSize)),
            Clamp(top, virtualTop, Math.Max(virtualTop, virtualBottom - MiniWindowSize)));
    }

    public static bool IsDrag(double deltaX, double deltaY)
    {
        return Math.Sqrt(deltaX * deltaX + deltaY * deltaY) >= MiniDragThreshold;
    }

    private static double Clamp(double value, double min, double max)
    {
        if (double.IsNaN(value))
        {
            return min;
        }

        return value < min ? min : value > max ? max : value;
    }
}
