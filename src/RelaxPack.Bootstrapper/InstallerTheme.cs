using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RelaxPack.Bootstrapper;

/// <summary>
/// Windows 11 Fluent 2 colors, system theme detection, and DWM window chrome
/// shared by the native setup dialogs.
/// GDI colors are COLORREF values (0x00BBGGRR), so always build them through
/// <see cref="Rgb"/> instead of pasting RGB hex literals into a brush.
/// </summary>
internal static partial class InstallerTheme
{
    public static uint Rgb(byte red, byte green, byte blue) =>
        (uint)(red | (green << 8) | (blue << 16));

    public readonly record struct Palette(
        bool IsDark,
        uint Backdrop,
        uint Layer,
        uint Card,
        uint CardHover,
        uint CardPressed,
        uint NavSelected,
        uint Border,
        uint ControlBorder,
        uint ControlElevation,
        uint InputRestBottom,
        uint Accent,
        uint AccentHover,
        uint AccentPressed,
        uint AccentBottom,
        uint AccentText,
        uint OnAccent,
        uint Ink,
        uint Secondary,
        uint Muted,
        uint DisabledText,
        uint InfoFill,
        uint Success,
        uint SuccessSoft,
        uint Caution,
        uint CautionSoft,
        uint Track,
        uint FocusRing);

    public static readonly Palette Light = new(
        IsDark: false,
        Backdrop: Rgb(243, 243, 243),          // #F3F3F3 SolidBackgroundFillColorBase
        Layer: Rgb(249, 249, 249),             // #F9F9F9 LayerFillColorDefault
        Card: Rgb(255, 255, 255),              // #FFFFFF CardBackgroundFillColorDefault
        CardHover: Rgb(246, 246, 246),         // #F6F6F6 ControlFillColorSecondary
        CardPressed: Rgb(239, 239, 239),       // #EFEFEF ControlFillColorTertiary
        NavSelected: Rgb(233, 233, 233),       // #E9E9E9 SubtleFillColorSecondary
        Border: Rgb(229, 229, 229),            // #E5E5E5 CardStrokeColorDefault
        ControlBorder: Rgb(220, 220, 220),     // #DCDCDC ControlStrokeColorDefault
        ControlElevation: Rgb(196, 196, 196),  // #C4C4C4 ControlElevationBorderBrush bottom
        InputRestBottom: Rgb(134, 134, 134),   // #868686 TextBox resting bottom accent
        Accent: Rgb(0, 95, 184),               // #005FB8 AccentFillColorDefault
        AccentHover: Rgb(25, 110, 192),        // #196EC0 AccentFillColorSecondary
        AccentPressed: Rgb(0, 76, 148),        // #004C94 AccentFillColorTertiary
        AccentBottom: Rgb(0, 69, 134),         // #004586 AccentControlElevation bottom
        AccentText: Rgb(0, 95, 184),           // #005FB8 AccentTextFillColorPrimary
        OnAccent: Rgb(255, 255, 255),          // #FFFFFF TextOnAccentFillColorPrimary
        Ink: Rgb(26, 26, 26),                  // #1A1A1A TextFillColorPrimary
        Secondary: Rgb(92, 92, 92),            // #5C5C5C TextFillColorSecondary
        Muted: Rgb(118, 118, 118),             // #767676 TextFillColorTertiary
        DisabledText: Rgb(158, 158, 158),      // #9E9E9E TextFillColorDisabled
        InfoFill: Rgb(244, 244, 244),          // #F4F4F4 InfoBar informational surface
        Success: Rgb(15, 123, 15),             // #0F7B0F SystemFillColorSuccess
        SuccessSoft: Rgb(223, 246, 221),       // #DFF6DD SystemFillColorSuccessBackground
        Caution: Rgb(196, 43, 28),             // #C42B1C SystemFillColorCritical
        CautionSoft: Rgb(253, 231, 233),       // #FDE7E9 SystemFillColorCriticalBackground
        Track: Rgb(223, 223, 223),             // #DFDFDF ProgressBar track
        FocusRing: Rgb(26, 26, 26));           // #1A1A1A FocusStrokeColorOuter

    public static readonly Palette Dark = new(
        IsDark: true,
        Backdrop: Rgb(32, 32, 32),             // #202020 SolidBackgroundFillColorBase
        Layer: Rgb(39, 39, 39),                // #272727 LayerFillColorDefault
        Card: Rgb(45, 45, 45),                 // #2D2D2D CardBackgroundFillColorDefault
        CardHover: Rgb(54, 54, 54),            // #363636 ControlFillColorSecondary
        CardPressed: Rgb(40, 40, 40),          // #282828 ControlFillColorTertiary
        NavSelected: Rgb(46, 46, 46),          // #2E2E2E SubtleFillColorSecondary
        Border: Rgb(56, 56, 56),               // #383838 CardStrokeColorDefault
        ControlBorder: Rgb(61, 61, 61),        // #3D3D3D ControlStrokeColorDefault
        ControlElevation: Rgb(74, 74, 74),     // #4A4A4A ControlElevationBorderBrush
        InputRestBottom: Rgb(154, 154, 154),   // #9A9A9A TextBox resting bottom accent
        Accent: Rgb(96, 205, 255),             // #60CDFF AccentFillColorDefault (Dark)
        AccentHover: Rgb(87, 188, 235),        // #57BCEB AccentFillColorSecondary
        AccentPressed: Rgb(79, 170, 212),      // #4FAAD4 AccentFillColorTertiary
        AccentBottom: Rgb(71, 153, 191),       // #4799BF AccentControlElevation bottom
        AccentText: Rgb(153, 235, 255),        // #99EBFF AccentTextFillColorPrimary
        OnAccent: Rgb(0, 0, 0),                // #000000 TextOnAccentFillColorPrimary (Dark)
        Ink: Rgb(255, 255, 255),               // #FFFFFF TextFillColorPrimary
        Secondary: Rgb(207, 207, 207),         // #CFCFCF TextFillColorSecondary
        Muted: Rgb(158, 158, 158),             // #9E9E9E TextFillColorTertiary
        DisabledText: Rgb(112, 112, 112),      // #707070 TextFillColorDisabled
        InfoFill: Rgb(45, 45, 45),             // #2D2D2D InfoBar informational surface
        Success: Rgb(108, 203, 95),            // #6CCB5F SystemFillColorSuccess
        SuccessSoft: Rgb(57, 61, 27),          // #393D1B SystemFillColorSuccessBackground
        Caution: Rgb(255, 153, 164),           // #FF99A4 SystemFillColorCritical
        CautionSoft: Rgb(68, 39, 38),          // #442726 SystemFillColorCriticalBackground
        Track: Rgb(69, 69, 69),                // #454545 ProgressBar track
        FocusRing: Rgb(255, 255, 255));        // #FFFFFF FocusStrokeColorOuter

    public static Palette Current => IsSystemDarkMode() ? Dark : Light;

    public static bool IsSystemDarkMode()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
                return value == 0;
        }
        catch
        {
            // Fall back to light mode if registry access is unavailable.
        }
        return false;
    }

    public static void ApplyWindowChrome(nint window, Palette palette)
    {
        if (window == 0 || !OperatingSystem.IsWindows())
            return;
        const int useImmersiveDarkMode = 20;
        const int windowCornerPreference = 33;
        const int captionColor = 35;
        const int textColor = 36;
        const int roundCorners = 2;

        int dark = palette.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(window, useImmersiveDarkMode, ref dark, sizeof(int));

        int corner = roundCorners;
        _ = DwmSetWindowAttribute(window, windowCornerPreference, ref corner, sizeof(int));

        uint caption = palette.Backdrop;
        _ = DwmSetWindowAttribute(window, captionColor, ref caption, sizeof(uint));

        uint text = palette.Ink;
        _ = DwmSetWindowAttribute(window, textColor, ref text, sizeof(uint));
    }

    public static void ApplyControlTheme(nint control, bool isDark)
    {
        if (control == 0 || !OperatingSystem.IsWindows())
            return;
        _ = SetWindowTheme(control, isDark ? "DarkMode_Explorer" : "Explorer", null);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref uint value, int size);

    [LibraryImport("uxtheme.dll", EntryPoint = "SetWindowTheme", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetWindowTheme(nint hwnd, string? subAppName, string? subIdList);
}
