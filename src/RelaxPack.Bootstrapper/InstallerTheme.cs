namespace RelaxPack.Bootstrapper;

/// <summary>
/// Colors and measurements shared by the native setup dialogs.
/// GDI colors are COLORREF values (0x00BBGGRR), so always build them through
/// <see cref="Rgb"/> instead of pasting RGB hex literals into a brush.
/// </summary>
internal static class InstallerTheme
{
    public static uint Rgb(byte red, byte green, byte blue) =>
        (uint)(red | (green << 8) | (blue << 16));

    public static readonly uint HeaderStart = Rgb(23, 55, 138);   // #17378A
    public static readonly uint HeaderEnd = Rgb(37, 99, 235);     // #2563EB
    public static readonly uint Accent = Rgb(37, 99, 235);        // #2563EB
    public static readonly uint AccentHover = Rgb(29, 78, 216);   // #1D4ED8
    public static readonly uint AccentPressed = Rgb(30, 64, 175); // #1E40AF
    public static readonly uint AccentSoft = Rgb(239, 246, 255);  // #EFF6FF
    public static readonly uint Ink = Rgb(15, 23, 42);            // #0F172A
    public static readonly uint Secondary = Rgb(71, 85, 105);     // #475569
    public static readonly uint Muted = Rgb(100, 116, 139);       // #64748B
    public static readonly uint Border = Rgb(226, 232, 240);      // #E2E8F0
    public static readonly uint BorderStrong = Rgb(203, 213, 225);// #CBD5E1
    public static readonly uint Surface = Rgb(255, 255, 255);     // #FFFFFF
    public static readonly uint Canvas = Rgb(248, 250, 252);      // #F8FAFC
    public static readonly uint RowHover = Rgb(241, 245, 249);    // #F1F5F9
    public static readonly uint Success = Rgb(22, 163, 74);       // #16A34A
    public static readonly uint SuccessSoft = Rgb(220, 252, 231); // #DCFCE7
    public static readonly uint FocusSoft = Rgb(147, 197, 253);   // #93C5FD
    public static readonly uint HeaderMuted = Rgb(219, 234, 254); // #DBEAFE
    public static readonly uint HeaderPill = Rgb(59, 130, 246);   // #3B82F6
    public static readonly uint DisabledText = Rgb(148, 163, 184);// #94A3B8
}
