using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private static void PaintWizardChrome(nint window, nint context, WizardState state)
    {
        if (context == 0)
            return;
        GetClientRect(window, out var surface);
        var (extraWidth, extraHeight) = state.Layout?.Extra(window) ?? (0, 0);
        var header = Map(0, 0, WizardWidth, 58);
        var rail = Map(0, 58, 90, 250);
        var railEdge = Map(89, 58, 90, 250);
        var footerEdge = Map(0, 250, WizardWidth, 251);
        footerEdge.Top += extraHeight;
        footerEdge.Bottom += extraHeight;
        footerEdge.Right = surface.Right;
        rail.Bottom += extraHeight;
        railEdge.Bottom += extraHeight;
        header.Right = surface.Right;
        int saved = SaveDC(context);
        if (saved == 0)
            return;
        try
        {
            Fill(surface, InstallerTheme.Surface);
            Fill(rail, InstallerTheme.Canvas);
            Fill(railEdge, InstallerTheme.Border);
            Fill(footerEdge, InstallerTheme.Border);

            var vertices = stackalloc GradientVertex[]
            {
                new(header.Left, header.Top, 0x1700, 0x3700, 0x8a00, 0),
                new(header.Right, header.Bottom, 0x2500, 0x6300, 0xeb00, 0)
            };
            var mesh = new GradientRectangle(0, 1);
            GradientFill(context, vertices, 2, in mesh, 1, 0);

            DrawHeader(window, context, state);
            DrawSteps(window, context, state);

            if (state.Page == 0)
                DrawWelcomeSummary(window, context, state);
            else if (state.Page == 1)
                DrawLocationPage(window, context, state);
            else if (state.Page == 2)
            {
                if (state.Upgrade is null)
                    DrawOptionsPage(window, context, state);
                else
                    DrawUpgradeProgress(window, context, state.DisplayedUpgradePercentage, extraWidth);
            }
            else if (state.Page == 3)
                DrawFinishPage(window, context, state);
        }
        finally { RestoreDC(context, saved); }

        WizardRect Map(int left, int top, int right, int bottom)
        {
            var rectangle = new WizardRect(left, top, right, bottom);
            MapDialogRect(window, ref rectangle);
            return rectangle;
        }

        void Fill(WizardRect bounds, uint color)
        {
            nint brush = CreateSolidBrush(color);
            FillRect(context, in bounds, brush);
            DeleteObject(brush);
        }

    }

    private static void DrawHeader(nint window, nint context, WizardState state)
    {
        int dpi = (int)GetDpiForWindow(window);
        var tile = new WizardRect(18, 11, 54, 47);
        Map(window, ref tile);
        nint tileBrush = CreateSolidBrush(InstallerTheme.Surface);
        nint tilePen = CreatePen(0, 1, InstallerTheme.Surface);
        nint previousBrush = SelectObject(context, tileBrush), previousPen = SelectObject(context, tilePen);
        RoundRect(context, tile.Left, tile.Top, tile.Right, tile.Bottom, dpi * 8 / 96, dpi * 8 / 96);
        SelectObject(context, previousBrush);
        SelectObject(context, previousPen);
        DeleteObject(tileBrush);
        DeleteObject(tilePen);
        if (state.Icon != 0)
        {
            var icon = new WizardRect(21, 14, 51, 44);
            Map(window, ref icon);
            int size = Math.Min(icon.Right - icon.Left, icon.Bottom - icon.Top);
            DrawIconEx(context, (icon.Left + icon.Right - size) / 2, (icon.Top + icon.Bottom - size) / 2,
                state.Icon, size, size, 0, 0, 3);
        }

        var pill = new WizardRect(346, 18, 414, 36);
        Map(window, ref pill);
        int extraWidth = state.Layout?.Extra(window).Width ?? 0;
        pill.Left += extraWidth;
        pill.Right += extraWidth;
        nint pillBrush = CreateSolidBrush(InstallerTheme.HeaderPill);
        nint pillPen = CreatePen(0, 1, InstallerTheme.HeaderPill);
        previousBrush = SelectObject(context, pillBrush);
        previousPen = SelectObject(context, pillPen);
        RoundRect(context, pill.Left, pill.Top, pill.Right, pill.Bottom, dpi * 9 / 96, dpi * 9 / 96);
        SelectObject(context, previousBrush);
        SelectObject(context, previousPen);
        DeleteObject(pillBrush);
        DeleteObject(pillPen);
        DrawMappedText(window, context, "RELAXPACK", 346, 18, 414, 36, state.SmallFont,
            InstallerTheme.Surface, 0x00000025, moveRight: extraWidth); // center, vcenter, single line, no prefix
    }

    private static void DrawSteps(nint window, nint context, WizardState state)
    {
        for (int step = 0; step < 4; step++)
        {
            int center = 83 + step * 34;
            if (step < 3)
            {
                var line = new WizardRect(20, center + 8, 20, center + 26);
                Map(window, ref line);
                uint color = step < state.Page ? InstallerTheme.Accent : InstallerTheme.BorderStrong;
                using var _ = new PenScope(context, color, 2, (int)GetDpiForWindow(window));
                MoveToEx(context, line.Left, line.Top, 0);
                LineTo(context, line.Right, line.Bottom);
            }
            if (step == state.Page)
            {
                var pill = new WizardRect(6, center - 13, 84, center + 13);
                Map(window, ref pill);
                nint brush = CreateSolidBrush(InstallerTheme.AccentSoft);
                nint pen = CreatePen(0, 1, InstallerTheme.AccentSoft);
                nint previousBrush = SelectObject(context, brush), previousPen = SelectObject(context, pen);
                RoundRect(context, pill.Left, pill.Top, pill.Right, pill.Bottom,
                    (int)GetDpiForWindow(window) * 7 / 96, (int)GetDpiForWindow(window) * 7 / 96);
                SelectObject(context, previousBrush);
                SelectObject(context, previousPen);
                DeleteObject(brush);
                DeleteObject(pen);
            }
            var circle = new WizardRect(12, center - 8, 28, center + 8);
            Map(window, ref circle);
            if (step < state.Page)
            {
                CircleMapped(context, circle, InstallerTheme.Accent, InstallerTheme.Accent);
                var first = new WizardRect(16, center, 19, center + 3);
                var second = new WizardRect(19, center + 3, 24, center - 3);
                Map(window, ref first);
                Map(window, ref second);
                using var pen = new PenScope(context, InstallerTheme.Surface, 2, (int)GetDpiForWindow(window));
                MoveToEx(context, first.Left, first.Top, 0);
                LineTo(context, second.Left, second.Top);
                LineTo(context, second.Right, second.Bottom);
            }
            else
            {
                CircleMapped(context, circle, step == state.Page ? InstallerTheme.Accent : InstallerTheme.Surface,
                    step == state.Page ? InstallerTheme.Accent : InstallerTheme.BorderStrong);
                DrawMappedText(window, context, (step + 1).ToString(), 12, center - 8, 28, center + 8,
                    state.SmallFont, step == state.Page ? InstallerTheme.Surface : InstallerTheme.Muted, 0x00000025);
            }
        }
    }

    private static void DrawWelcomeSummary(nint window, nint context, WizardState state)
    {
        var card = new WizardRect(114, 132, 414, 204);
        Map(window, ref card);
        int extraWidth = state.Layout?.Extra(window).Width ?? 0;
        card.Right += extraWidth;
        RoundedPanel(context, card, InstallerTheme.Canvas, InstallerTheme.Border, (int)GetDpiForWindow(window));
        if (state.Upgrade is not null)
        {
            DrawMappedText(window, context, state.Catalog["selectDirectory"], 128, 143, 402, 163,
                state.BodyFont, InstallerTheme.Secondary, 0x00000024, growRight: extraWidth);
            DrawMappedText(window, context, state.Directory, 128, 163, 402, 188,
                state.BodyFont, InstallerTheme.Ink, 0x00004024, growRight: extraWidth);
            return;
        }
        string version = $"{state.Catalog["wizardVersion"]} {state.Product.Version}   ·   {state.Catalog["publisher"]} {state.Product.Publisher}";
        string scope = $"{state.Catalog["currentUser"]}   ·   {state.Catalog["wizardPayload"]} {state.Bytes / 1048576d:N1} MiB";
        DrawMappedText(window, context, version, 128, 138, 402, 158, state.BodyFont, InstallerTheme.Ink, 0x00000024, growRight: extraWidth);
        DrawMappedText(window, context, scope, 128, 158, 402, 176, state.BodyFont, InstallerTheme.Secondary, 0x00000024, growRight: extraWidth);
    }

    private static void DrawLocationPage(nint window, nint context, WizardState state)
    {
        var field = new WizardRect(114, 131, 362, 151);
        Map(window, ref field);
        int extraWidth = state.Layout?.Extra(window).Width ?? 0;
        field.Right += extraWidth;
        int dpi = (int)GetDpiForWindow(window);
        bool focused = GetFocus() == GetDlgItem(window, WizardPath);
        nint border = CreateSolidBrush(focused ? InstallerTheme.Accent : InstallerTheme.BorderStrong);
        FrameRect(context, in field, border);
        DeleteObject(border);

        var card = new WizardRect(114, 172, 414, 214);
        Map(window, ref card);
        card.Right += extraWidth;
        RoundedPanel(context, card, InstallerTheme.Canvas, InstallerTheme.Border, dpi);
        var badge = new WizardRect(124, 185, 140, 201);
        Map(window, ref badge);
        CircleMapped(context, badge, InstallerTheme.Accent, InstallerTheme.Accent);
        var dot = new WizardRect(131, 188, 133, 190);
        Map(window, ref dot);
        CircleMapped(context, dot, InstallerTheme.Surface, InstallerTheme.Surface);
        var stem = new WizardRect(132, 192, 132, 198);
        Map(window, ref stem);
        using var pen = new PenScope(context, InstallerTheme.Surface, 2, dpi);
        MoveToEx(context, stem.Left, stem.Top, 0);
        LineTo(context, stem.Right, stem.Bottom);
    }

    private static void DrawOptionsPage(nint window, nint context, WizardState state)
    {
        if (state.Options.Length == 0)
            return;
        var card = new WizardRect(114, 136, 414, (short)(152 + state.Options.Length * 18));
        Map(window, ref card);
        card.Right += state.Layout?.Extra(window).Width ?? 0;
        RoundedPanel(context, card, InstallerTheme.Canvas, InstallerTheme.Border, (int)GetDpiForWindow(window));
    }

    private static WizardRect UpgradeTrack => new(114, 136, 414, 145);

    private static void DrawUpgradeProgress(nint window, nint context, int percentage, int extraWidth)
    {
        var track = UpgradeTrack;
        Map(window, ref track);
        track.Right += extraWidth;
        int dpi = (int)GetDpiForWindow(window);
        RoundedPanel(context, track, InstallerTheme.Canvas, InstallerTheme.Border, dpi);
        if (percentage <= 0)
            return;
        track.Right = track.Left + (track.Right - track.Left) * percentage / 100;
        RoundedPanel(context, track, InstallerTheme.Accent, InstallerTheme.Accent, dpi);
    }

    private static void DrawFinishPage(nint window, nint context, WizardState state)
    {
        bool failed = state.Upgrade?.Failure is not null;
        if (state.CanLaunch && !failed)
        {
            var card = new WizardRect(114, 158, 414, 192);
            Map(window, ref card);
            card.Right += state.Layout?.Extra(window).Width ?? 0;
            RoundedPanel(context, card, InstallerTheme.Canvas, InstallerTheme.Border, (int)GetDpiForWindow(window));
        }
        bool information = state.Preview || failed;
        uint fill = information ? InstallerTheme.AccentSoft : InstallerTheme.SuccessSoft;
        uint ink = information ? InstallerTheme.Accent : InstallerTheme.Success;
        var circle = new WizardRect(114, 76, 154, 116);
        Map(window, ref circle);
        CircleMapped(context, circle, fill, fill);
        if (information)
            DrawMappedText(window, context, failed ? "!" : "i", 114, 76, 154, 116, state.HeadingFont, ink, 0x00000025);
        else
        {
            var first = new WizardRect(124, 97, 131, 104);
            var second = new WizardRect(131, 104, 143, 90);
            Map(window, ref first);
            Map(window, ref second);
            using var pen = new PenScope(context, ink, 3, (int)GetDpiForWindow(window));
            MoveToEx(context, first.Left, first.Top, 0);
            LineTo(context, second.Left, second.Top);
            LineTo(context, second.Right, second.Bottom);
        }
    }

    private static void RoundedPanel(nint context, WizardRect bounds, uint fill, uint border, int dpi)
    {
        nint brush = CreateSolidBrush(fill), pen = CreatePen(0, 1, border);
        nint previousBrush = SelectObject(context, brush), previousPen = SelectObject(context, pen);
        int radius = Math.Max(6, dpi * 8 / 96);
        RoundRect(context, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, radius, radius);
        SelectObject(context, previousBrush);
        SelectObject(context, previousPen);
        DeleteObject(brush);
        DeleteObject(pen);
    }

    private static void CircleMapped(nint context, WizardRect bounds, uint fill, uint border)
    {
        nint brush = CreateSolidBrush(fill), pen = CreatePen(0, 1, border);
        nint previousBrush = SelectObject(context, brush), previousPen = SelectObject(context, pen);
        Ellipse(context, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        SelectObject(context, previousBrush);
        SelectObject(context, previousPen);
        DeleteObject(brush);
        DeleteObject(pen);
    }

    private static void DrawMappedText(nint window, nint context, string value, int left, int top, int right, int bottom,
        nint font, uint color, uint flags, int moveRight = 0, int growRight = 0)
    {
        var mapped = new WizardRect(left, top, right, bottom);
        Map(window, ref mapped);
        var bounds = new Rect(mapped.Left + moveRight, mapped.Top, mapped.Right + moveRight + growRight, mapped.Bottom);
        nint previous = font == 0 ? 0 : SelectObject(context, font);
        SetBkMode(context, 1);
        SetTextColor(context, color);
        fixed (char* text = value)
            DrawText(context, text, value.Length, ref bounds, flags | 0x800);
        if (previous != 0)
            SelectObject(context, previous);
    }

    private static void Map(nint window, ref WizardRect rectangle) => MapDialogRect(window, ref rectangle);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct GradientVertex(int X, int Y, ushort Red, ushort Green, ushort Blue, ushort Alpha);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct GradientRectangle(uint First, uint Second);

    private sealed class PenScope : IDisposable
    {
        private readonly nint context;
        private readonly nint previous;
        private readonly nint pen;
        public PenScope(nint context, uint color, int width, int dpi)
        {
            this.context = context;
            pen = CreatePen(0, Math.Max(1, width * dpi / 96), color);
            previous = SelectObject(context, pen);
        }
        public void Dispose()
        {
            SelectObject(context, previous);
            DeleteObject(pen);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    private static partial int FrameRect(nint context, in WizardRect bounds, nint brush);

    [LibraryImport("msimg32.dll")]
    private static partial int GradientFill(nint context, GradientVertex* vertices, uint vertexCount,
        in GradientRectangle mesh, uint meshCount, uint mode);

    [LibraryImport("user32.dll")]
    private static partial int DrawIconEx(nint context, int x, int y, nint icon, int width, int height,
        uint frame, nint brush, uint flags);

    [LibraryImport("gdi32.dll")]
    private static partial nint GetStockObject(int index);

    [LibraryImport("gdi32.dll")]
    private static partial int Ellipse(nint context, int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    private static partial int MoveToEx(nint context, int x, int y, nint previous);

    [LibraryImport("gdi32.dll")]
    private static partial int LineTo(nint context, int x, int y);
}
