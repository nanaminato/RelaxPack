using RelaxPack.Core;
using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private const uint DpiChangedMessage = 0x02E0, RefreshDpiMessage = 0x8050;
    private static readonly Lazy<nuint> DrawingToken = new(() =>
        GdiplusStartup(out nuint token, new GdiStartupInput { Version = 1 }, 0) == 0 ? token : 0);

    private static nint ReplaceFont(nint font, int points, int weight, uint dpi, string face)
    {
        nint replacement = CreateUiFont(points, weight, dpi, face);
        if (replacement == 0)
            return font;
        if (font != 0)
            DeleteObject(font);
        return replacement;
    }

    private static nint RefreshCaptionIcon(nint window, uint dpi, nint previous)
    {
        int width = GetSystemMetricsForDpi(49, dpi); // SM_CXSMICON
        int height = GetSystemMetricsForDpi(50, dpi); // SM_CYSMICON
        if (LoadIconWithScaleDown(GetModuleHandle(0), Bundle.InstallerIconResourceId, width, height, out nint icon) < 0)
            return previous;
        SendMessage(window, 0x0080, 0, icon); // WM_SETICON, ICON_SMALL
        if (previous != 0)
            DestroyIcon(previous);
        return icon;
    }

    private static void DrawProductIcon(nint context, WizardRect bounds)
    {
        int size = Math.Min(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
        if (size <= 0 ||
            LoadIconWithScaleDown(GetModuleHandle(0), Bundle.InstallerIconResourceId, size, size, out nint icon) < 0)
            return;
        try
        {
            DrawIconEx(context, (bounds.Left + bounds.Right - size) / 2, (bounds.Top + bounds.Bottom - size) / 2,
                icon, size, size, 0, 0, 3);
        }
        finally { DestroyIcon(icon); }
    }

    private static void DrawCheck(nint context, uint color, float width, WindowPoint first, WindowPoint middle, WindowPoint last)
    {
        if (DrawingToken.Value != 0 && GdipCreateFromHDC(context, out nint graphics) == 0)
        {
            try
            {
                if (GdipSetSmoothingMode(graphics, 4) == 0 && // SmoothingModeAntiAlias
                    GdipCreatePen1(ToArgb(color), width, 2, out nint pen) == 0) // UnitPixel
                {
                    try
                    {
                        GdipSetPenLineJoin(pen, 2); // LineJoinRound
                        WindowPoint* points = stackalloc WindowPoint[] { first, middle, last };
                        if (GdipDrawLinesI(graphics, pen, points, 3) == 0)
                            return;
                    }
                    finally { GdipDeletePen(pen); }
                }
            }
            finally { GdipDeleteGraphics(graphics); }
        }

        nint fallback = CreatePen(0, Math.Max(1, (int)Math.Round(width)), color);
        if (fallback == 0)
            return;
        nint previous = SelectObject(context, fallback);
        MoveToEx(context, first.X, first.Y, 0);
        LineTo(context, middle.X, middle.Y);
        LineTo(context, last.X, last.Y);
        SelectObject(context, previous);
        DeleteObject(fallback);
    }

    private static uint ToArgb(uint color) =>
        0xff000000 | ((color & 0xff) << 16) | (color & 0xff00) | ((color >> 16) & 0xff);

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiStartupInput
    {
        public uint Version;
        public nint DebugCallback;
        public int SuppressBackgroundThread, SuppressExternalCodecs;
    }

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("comctl32.dll")]
    private static partial int LoadIconWithScaleDown(nint module, nint resource, int width, int height, out nint icon);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdiplusStartup(out nuint token, in GdiStartupInput input, nint output);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipCreateFromHDC(nint context, out nint graphics);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipSetSmoothingMode(nint graphics, int mode);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipCreatePen1(uint color, float width, int unit, out nint pen);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipSetPenLineJoin(nint pen, int join);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipDrawLinesI(nint graphics, nint pen, WindowPoint* points, int count);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipDeletePen(nint pen);

    [LibraryImport("gdiplus.dll")]
    private static partial int GdipDeleteGraphics(nint graphics);
}
