using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private static void PaintLanguageChrome(nint window, nint context)
    {
        if (context == 0)
            return;
        GetClientRect(window, out var surface);
        var data = (DocumentData*)GetWindowLongPtr(window, 2 * sizeof(nint));
        var (extraWidth, extraHeight) = data is not null && data->Layout != 0
            ? ((DialogLayout)GCHandle.FromIntPtr(data->Layout).Target!).Extra(window) : (0, 0);
        var header = Map(0, 0, 260, 56);
        var divider = Map(18, 150, 242, 151);
        header.Right = surface.Right;
        divider.Right += extraWidth;
        divider.Top += extraHeight;
        divider.Bottom += extraHeight;
        int saved = SaveDC(context);
        if (saved == 0)
            return;
        try
        {
            nint white = CreateSolidBrush(InstallerTheme.Surface);
            FillRect(context, in surface, white);
            DeleteObject(white);

            var vertices = stackalloc GradientVertex[]
            {
                new(header.Left, header.Top, 0x1700, 0x3700, 0x8a00, 0),
                new(header.Right, header.Bottom, 0x2500, 0x6300, 0xeb00, 0)
            };
            var mesh = new GradientRectangle(0, 1);
            GradientFill(context, vertices, 2, in mesh, 1, 0);

            nint tile = CreateSolidBrush(InstallerTheme.Surface);
            nint tilePen = CreatePen(0, 1, InstallerTheme.Surface);
            nint previousBrush = SelectObject(context, tile);
            nint previousPen = SelectObject(context, tilePen);
            var tileBounds = Map(16, 10, 54, 48);
            RoundRect(context, tileBounds.Left, tileBounds.Top, tileBounds.Right, tileBounds.Bottom,
                Math.Max(6, (int)GetDpiForWindow(window) * 8 / 96),
                Math.Max(6, (int)GetDpiForWindow(window) * 8 / 96));
            SelectObject(context, previousBrush);
            SelectObject(context, previousPen);
            DeleteObject(tile);
            DeleteObject(tilePen);

            nint line = CreateSolidBrush(InstallerTheme.Border);
            FillRect(context, in divider, line);
            DeleteObject(line);

            if (data is not null && data->SmallFont != 0)
            {
                nint previousFont = SelectObject(context, data->SmallFont);
                SetBkMode(context, 1);
                SetTextColor(context, InstallerTheme.Muted);
                var mapped = Map(18, 164, 84, 182);
                var footer = new Rect(mapped.Left, mapped.Top + extraHeight, mapped.Right, mapped.Bottom + extraHeight);
                fixed (char* text = "RelaxPack")
                    DrawText(context, text, 9, ref footer, 0x00008824); // left, vcenter, single line, no prefix
                SelectObject(context, previousFont);
            }
        }
        finally
        {
            RestoreDC(context, saved);
        }

        WizardRect Map(int left, int top, int right, int bottom)
        {
            var rectangle = new WizardRect(left, top, right, bottom);
            MapDialogRect(window, ref rectangle);
            return rectangle;
        }
    }
}
