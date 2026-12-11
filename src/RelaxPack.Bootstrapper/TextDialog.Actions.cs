using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private static bool TryDrawAction(nint dialog, nint notification, WizardState? wizard = null, InstallerTheme.Palette? palette = null)
    {
        if (notification == 0)
            return false;

        var draw = (DrawItem*)notification;
        const uint buttonControl = 4;
        if (draw->Type != buttonControl)
            return false;

        var theme = palette ?? wizard?.Theme ?? InstallerTheme.Current;
        if (wizard is not null && draw->Id == WizardLaunch)
            return TryDrawOption(dialog, draw, wizard.LaunchSelected, theme);
        if (wizard is not null && draw->Id >= WizardOptionBase &&
            draw->Id < WizardOptionBase + (uint)wizard.Selected.Length)
            return TryDrawOption(dialog, draw, wizard.Selected[(int)(draw->Id - WizardOptionBase)], theme);
        if (draw->Id is not (AcceptId or DeclineId or SkipId) && !(wizard is not null && draw->Id == WizardBrowse))
            return false;

        var contrast = new ContrastSettings { Size = (uint)sizeof(ContrastSettings) };
        const uint getHighContrast = 0x0042, highContrastOn = 1;
        bool useSystemColors = !ReadContrastSettings(getHighContrast, contrast.Size, ref contrast, 0) ||
            (contrast.Flags & highContrastOn) != 0;
        const uint selected = 1, disabled = 4, focus = 0x10, hot = 0x40, noFocusRect = 0x0200;

        bool primary = draw->Id == AcceptId;
        bool pressed = (draw->State & selected) != 0;
        bool hovered = (draw->State & hot) != 0;
        bool isDisabled = (draw->State & disabled) != 0;

        uint fill = primary
            ? pressed ? theme.AccentPressed : hovered ? theme.AccentHover : theme.Accent
            : pressed ? theme.CardPressed : hovered ? theme.CardHover : theme.Card;
        uint ink = primary ? theme.OnAccent : theme.Ink;
        uint outline = primary ? fill : theme.ControlBorder;
        uint elevation = primary ? theme.AccentBottom : theme.ControlElevation;

        if (useSystemColors || isDisabled)
        {
            const int buttonFace = 15, buttonShadow = 16, grayText = 17, buttonText = 18;
            if (useSystemColors)
            {
                fill = GetSysColor(buttonFace);
                ink = GetSysColor(isDisabled ? grayText : buttonText);
                outline = GetSysColor(buttonShadow);
                elevation = outline;
            }
            else
            {
                fill = theme.CardPressed;
                ink = theme.DisabledText;
                outline = theme.Border;
                elevation = theme.Border;
            }
        }

        nint brush = CreateSolidBrush(fill);
        nint pen = CreatePen(0, 1, outline);
        if (brush == 0 || pen == 0)
        {
            if (brush != 0) DeleteObject(brush);
            if (pen != 0) DeleteObject(pen);
            return false;
        }

        Rect bounds = draw->Bounds;
        nint context = draw->Context;
        int saved = SaveDC(context);
        if (saved == 0)
        {
            DeleteObject(brush);
            DeleteObject(pen);
            return false;
        }

        try
        {
            int dpi = Math.Max(96, (int)GetDpiForWindow(dialog));
            int radius = Math.Max(4, dpi * 5 / 96);

            // Clear button corners with the parent surface color so rounded edges stay crisp.
            bool inContentArea = wizard is not null && draw->Id == WizardBrowse;
            nint cornerFill = CreateSolidBrush(useSystemColors ? GetSysColor(15)
                : inContentArea ? theme.Layer : theme.Backdrop);
            if (cornerFill != 0)
            {
                FillRect(context, in bounds, cornerFill);
                DeleteObject(cornerFill);
            }

            SelectObject(context, brush);
            SelectObject(context, pen);
            RoundRect(context, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, radius, radius);

            // Subtle WinUI 3 bottom elevation hairline on resting/hovered buttons.
            if (!pressed && !isDisabled && !useSystemColors)
            {
                int inset = Math.Max(2, radius / 2);
                nint edgePen = CreatePen(0, 1, elevation);
                if (edgePen != 0)
                {
                    nint prevPen = SelectObject(context, edgePen);
                    MoveToEx(context, bounds.Left + inset, bounds.Bottom - 1, 0);
                    LineTo(context, bounds.Right - inset, bounds.Bottom - 1);
                    SelectObject(context, prevPen);
                    DeleteObject(edgePen);
                }
            }

            const uint getFont = 0x0031;
            nint font = SendMessage(draw->Window, getFont, 0, 0);
            if (font != 0)
                SelectObject(context, font);
            SetBkMode(context, 1);
            SetTextColor(context, ink);
            char* label = stackalloc char[256];
            int length = GetWindowText(draw->Window, label, 256);
            Rect labelBounds = new(bounds.Left + 8, bounds.Top, bounds.Right - 8, bounds.Bottom);
            const uint textFlags = 0x00008825; // Center, vertical center, single line, ellipsis, no prefix.
            DrawText(context, label, length, ref labelBounds, textFlags);

            if ((draw->State & focus) != 0 && (draw->State & noFocusRect) == 0)
            {
                if (useSystemColors)
                {
                    Rect ring = new(bounds.Left + 4, bounds.Top + 4, bounds.Right - 4, bounds.Bottom - 4);
                    DrawFocusRect(context, in ring);
                }
                else
                {
                    nint ringPen = CreatePen(0, 1, primary ? theme.OnAccent : theme.FocusRing);
                    nint ringBrush = GetStockObject(5);
                    nint previousPen = SelectObject(context, ringPen);
                    nint previousBrush = SelectObject(context, ringBrush);
                    int inset = Math.Max(2, dpi * 3 / 96);
                    int ringRadius = Math.Max(3, radius - 1);
                    RoundRect(context, bounds.Left + inset, bounds.Top + inset, bounds.Right - inset,
                        bounds.Bottom - inset, ringRadius, ringRadius);
                    SelectObject(context, previousPen);
                    SelectObject(context, previousBrush);
                    DeleteObject(ringPen);
                }
            }
        }
        finally
        {
            RestoreDC(context, saved);
            DeleteObject(brush);
            DeleteObject(pen);
        }

        return true;
    }

    private static bool TryDrawOption(nint dialog, DrawItem* draw, bool selected, InstallerTheme.Palette theme)
    {
        Rect bounds = draw->Bounds;
        nint context = draw->Context;
        int saved = SaveDC(context);
        if (saved == 0)
            return false;
        try
        {
            const uint hot = 0x40, focus = 0x10, disabled = 4, noFocusRect = 0x0200;
            int dpi = Math.Max(96, (int)GetDpiForWindow(dialog));
            bool hovered = (draw->State & hot) != 0;

            nint bgFill = CreateSolidBrush(theme.Card);
            FillRect(context, in bounds, bgFill);
            DeleteObject(bgFill);

            if (hovered)
            {
                nint hoverBrush = CreateSolidBrush(theme.CardHover);
                nint hoverPen = CreatePen(0, 1, theme.CardHover);
                nint prevB = SelectObject(context, hoverBrush);
                nint prevP = SelectObject(context, hoverPen);
                int r = Math.Max(4, dpi * 5 / 96);
                RoundRect(context, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, r, r);
                SelectObject(context, prevB);
                SelectObject(context, prevP);
                DeleteObject(hoverBrush);
                DeleteObject(hoverPen);
            }

            int size = Math.Max(14, dpi * 17 / 96);
            int left = bounds.Left + Math.Max(4, dpi * 4 / 96);
            int top = bounds.Top + (bounds.Bottom - bounds.Top - size) / 2;
            uint boxFillColor = selected
                ? (hovered ? theme.AccentHover : theme.Accent)
                : (hovered ? theme.CardHover : theme.Card);
            uint boxStrokeColor = selected ? boxFillColor : theme.InputRestBottom;

            nint boxBrush = CreateSolidBrush(boxFillColor);
            nint boxPen = CreatePen(0, Math.Max(1, dpi / 96), boxStrokeColor);
            nint previousBrush = SelectObject(context, boxBrush);
            nint previousPen = SelectObject(context, boxPen);
            int boxRadius = Math.Max(3, dpi * 4 / 96);
            RoundRect(context, left, top, left + size, top + size, boxRadius, boxRadius);
            SelectObject(context, previousBrush);
            SelectObject(context, previousPen);
            DeleteObject(boxBrush);
            DeleteObject(boxPen);

            if (selected)
            {
                nint checkPen = CreatePen(0, Math.Max(2, dpi * 2 / 96), theme.OnAccent);
                previousPen = SelectObject(context, checkPen);
                MoveToEx(context, left + size * 24 / 100, top + size * 52 / 100, 0);
                LineTo(context, left + size * 43 / 100, top + size * 71 / 100);
                LineTo(context, left + size * 76 / 100, top + size * 31 / 100);
                SelectObject(context, previousPen);
                DeleteObject(checkPen);
            }

            const uint getFont = 0x0031;
            nint font = SendMessage(draw->Window, getFont, 0, 0);
            if (font != 0)
                SelectObject(context, font);
            SetBkMode(context, 1);
            SetTextColor(context, (draw->State & disabled) != 0 ? theme.DisabledText : theme.Ink);
            char* label = stackalloc char[512];
            int length = GetWindowText(draw->Window, label, 512);
            Rect textBounds = new(left + size + Math.Max(8, dpi * 10 / 96), bounds.Top, bounds.Right - 4, bounds.Bottom);
            DrawText(context, label, length, ref textBounds, 0x00008824); // left, vcenter, single line, ellipsis, no prefix

            if ((draw->State & focus) != 0 && (draw->State & noFocusRect) == 0)
            {
                nint ringPen = CreatePen(0, 1, theme.FocusRing);
                nint ringBrush = GetStockObject(5);
                previousPen = SelectObject(context, ringPen);
                previousBrush = SelectObject(context, ringBrush);
                int pad = Math.Max(2, dpi * 2 / 96);
                RoundRect(context, left - pad, top - pad, left + size + pad, top + size + pad,
                    Math.Max(4, dpi * 5 / 96), Math.Max(4, dpi * 5 / 96));
                SelectObject(context, previousPen);
                SelectObject(context, previousBrush);
                DeleteObject(ringPen);
            }
        }
        finally
        {
            RestoreDC(context, saved);
        }
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawItem
    {
        public uint Type;
        public uint Id;
        public uint Item;
        public uint Action;
        public uint State;
        public nint Window;
        public nint Context;
        public Rect Bounds;
        public nuint ItemData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ContrastSettings
    {
        public uint Size;
        public uint Flags;
        public nint Scheme;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadContrastSettings(uint action, uint size, ref ContrastSettings settings, uint flags);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreatePen(int style, int width, uint color);

    [LibraryImport("gdi32.dll")]
    private static partial int SaveDC(nint context);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RestoreDC(nint context, int saved);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint context, nint value);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RoundRect(nint context, int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial int SetBkMode(nint context, int mode);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static partial int GetWindowText(nint window, char* text, int capacity);

    [LibraryImport("user32.dll", EntryPoint = "DrawTextW")]
    private static partial int DrawText(nint context, char* text, int length, ref Rect bounds, uint format);

    [LibraryImport("user32.dll", EntryPoint = "FillRect")]
    private static partial int FillRect(nint context, in Rect rectangle, nint brush);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DrawFocusRect(nint context, in Rect bounds);
}
