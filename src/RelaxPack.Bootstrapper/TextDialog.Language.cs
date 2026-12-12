using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private static void StyleLanguageSelector(nint control, bool dark)
    {
        var contrast = new ContrastSettings { Size = (uint)sizeof(ContrastSettings) };
        if (ReadContrastSettings(0x0042, contrast.Size, ref contrast, 0) && (contrast.Flags & 1) == 0)
            SetWindowSubclass(control, &LanguageMessage, WizardLanguage, dark ? 1u : 0u);
    }

    // Only replace the collapsed field. Windows owns the list, selection and keyboard behavior.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint LanguageMessage(nint control, uint message, nint wParam, nint lParam, nuint id, nuint dark)
    {
        const uint paint = 0x000F, printClient = 0x0318, eraseBackground = 0x0014;
        if (message == eraseBackground)
            return 1;
        if (message == paint || (message == printClient && wParam != 0))
        {
            PaintState state = default;
            nint context = message == paint ? BeginPaint(control, out state) : wParam;
            try
            {
                DrawLanguageSelector(control, context, dark != 0 ? InstallerTheme.Dark : InstallerTheme.Light);
            }
            finally
            {
                if (message == paint)
                    EndPaint(control, in state);
            }
            return 0;
        }

        nint result = DefSubclassProc(control, message, wParam, lParam);
        // Repaint after focus, keyboard selection, CB_SETCURSEL and CB_SHOWDROPDOWN.
        if (message is 0x0007 or 0x0008 or 0x0100 or 0x014E or 0x014F)
            InvalidateRect(control, 0, false);
        return result;
    }

    private static void DrawLanguageSelector(nint control, nint context, InstallerTheme.Palette theme)
    {
        GetClientRect(control, out var bounds);
        int dpi = Math.Max(96, (int)GetDpiForWindow(control));
        int pad = 11 * dpi / 96;
        nint background = CreateSolidBrush(theme.Card);
        FillRect(context, in bounds, background);
        DeleteObject(background);
        bool focused = GetFocus() == control || SendMessage(control, 0x0157, 0, 0) != 0; // CB_GETDROPPEDSTATE
        DrawFluentInputFrame(context, bounds, theme, dpi, focused);

        char* label = stackalloc char[256];
        int length = GetWindowText(control, label, 256);
        var text = new Rect(pad, 0, bounds.Right - 3 * pad, bounds.Bottom - 1);
        nint font = SendMessage(control, 0x0031, 0, 0);
        nint previous = font == 0 ? 0 : SelectObject(context, font);
        int mode = SetBkMode(context, 1);
        uint color = SetTextColor(context, theme.Ink);
        DrawText(context, label, length, ref text, 0x8824);
        SetTextColor(context, color);
        SetBkMode(context, mode);
        if (previous != 0)
            SelectObject(context, previous);

        int x = bounds.Right - 16 * dpi / 96, y = bounds.Bottom / 2;
        int half = 4 * dpi / 96;
        DrawCheck(context, theme.Secondary, 1.2f * dpi / 96,
            new(x - half, y - half / 2), new(x, y + half / 2), new(x + half, y - half / 2));
    }

    [LibraryImport("comctl32.dll")]
    private static partial int SetWindowSubclass(nint control,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> callback, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint control, uint message, nint wParam, nint lParam);
}
