using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private static void PaintDialogChrome(nint window, nint context, DocumentData* data)
    {
        if (context == 0 || data is null)
            return;
        var theme = data->Theme;
        int dpi = Math.Max(96, (int)GetDpiForWindow(window));
        GetClientRect(window, out var surface);
        var (extraWidth, extraHeight) = data->Layout != 0
            ? ((DialogLayout)GCHandle.FromIntPtr(data->Layout).Target!).Extra(window) : (0, 0);

        int saved = SaveDC(context);
        if (saved == 0)
            return;
        try
        {
            // Base Mica-style neutral backdrop.
            Fill(surface, theme.Backdrop);

            if (data->Language)
            {
                PaintLanguageBody(window, context, data, surface, extraWidth, extraHeight, dpi);
            }
            else
            {
                PaintStandardBody(window, context, data, surface, extraWidth, extraHeight, dpi);
            }
        }
        finally
        {
            RestoreDC(context, saved);
        }

        void Fill(WizardRect bounds, uint color)
        {
            nint brush = CreateSolidBrush(color);
            FillRect(context, in bounds, brush);
            DeleteObject(brush);
        }
    }

    private static void PaintLanguageBody(nint window, nint context, DocumentData* data, WizardRect surface,
        int extraWidth, int extraHeight, int dpi)
    {
        var theme = data->Theme;
        var content = MapRect(window, 0, 48, 260, 152);
        content.Right = surface.Right;
        content.Bottom += extraHeight;

        FillRectColor(context, content, theme.Layer);

        var topLine = new WizardRect(0, content.Top, surface.Right, content.Top + 1);
        var bottomLine = new WizardRect(0, content.Bottom, surface.Right, content.Bottom + 1);
        FillRectColor(context, topLine, theme.Border);
        FillRectColor(context, bottomLine, theme.Border);

        if (data->LargeIcon != 0)
        {
            var icon = MapRect(window, 16, 10, 44, 38);
            int size = Math.Min(icon.Right - icon.Left, icon.Bottom - icon.Top);
            DrawIconEx(context, (icon.Left + icon.Right - size) / 2, (icon.Top + icon.Bottom - size) / 2,
                data->LargeIcon, size, size, 0, 0, 3);
        }

        if (data->SmallFont != 0)
        {
            nint previousFont = SelectObject(context, data->SmallFont);
            SetBkMode(context, 1);
            SetTextColor(context, theme.Muted);
            var mapped = MapRect(window, 18, 162, 92, 180);
            var footer = new Rect(mapped.Left, mapped.Top + extraHeight, mapped.Right, mapped.Bottom + extraHeight);
            fixed (char* text = "RelaxPack")
                DrawText(context, text, 9, ref footer, 0x00008824); // left, vcenter, single line, no prefix
            SelectObject(context, previousFont);
        }
    }

    private static void PaintStandardBody(nint window, nint context, DocumentData* data, WizardRect surface,
        int extraWidth, int extraHeight, int dpi)
    {
        var theme = data->Theme;
        var footerTop = MapRect(window, 0, 0, 260, data->FooterTopDlu);
        int footerY = footerTop.Bottom + extraHeight;
        var headerBottom = MapRect(window, 0, 0, 260, 42);

        // Elevated content sheet between header and footer.
        var content = new WizardRect(0, headerBottom.Bottom, surface.Right, footerY);
        FillRectColor(context, content, theme.Layer);
        FillRectColor(context, new WizardRect(0, headerBottom.Bottom, surface.Right, headerBottom.Bottom + 1), theme.Border);
        FillRectColor(context, new WizardRect(0, footerY, surface.Right, footerY + 1), theme.Border);

        // App icon in header.
        if (data->LargeIcon != 0)
        {
            var icon = MapRect(window, 16, 9, 38, 31);
            int size = Math.Min(icon.Right - icon.Left, icon.Bottom - icon.Top);
            DrawIconEx(context, (icon.Left + icon.Right - size) / 2, (icon.Top + icon.Bottom - size) / 2,
                data->LargeIcon, size, size, 0, 0, 3);
        }

        // Frame around DocumentId (Fluent TextBox for editable path, Fluent Card for read-only content).
        if (data->Choices == 0)
        {
            nint doc = GetDlgItem(window, DocumentId);
            if (doc != 0)
            {
                GetWindowRect(doc, out var docBounds);
                MapWindowPoints(0, window, ref docBounds, 2);
                int padX = Math.Max(4, dpi * 5 / 96);
                int padY = Math.Max(3, dpi * 4 / 96);
                var frame = new WizardRect(docBounds.Left - padX, docBounds.Top - padY,
                    docBounds.Right + padX, docBounds.Bottom + padY);
                if (data->Capacity != 0)
                {
                    bool focused = GetFocus() == doc;
                    DrawFluentInputFrame(context, frame, theme, dpi, focused);
                }
                else
                {
                    RoundedPanel(context, frame, theme.Card, theme.Border, dpi, radiusPx: 6);
                }
            }
        }
    }

    private static WizardRect MapRect(nint window, int left, int top, int right, int bottom)
    {
        var rectangle = new WizardRect(left, top, right, bottom);
        MapDialogRect(window, ref rectangle);
        return rectangle;
    }

    private static void FillRectColor(nint context, WizardRect bounds, uint color)
    {
        nint brush = CreateSolidBrush(color);
        FillRect(context, in bounds, brush);
        DeleteObject(brush);
    }
}
