using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private static void PaintWizardChrome(nint window, nint context, WizardState state)
    {
        if (context == 0)
            return;
        var theme = state.Theme;
        int dpi = Math.Max(96, (int)GetDpiForWindow(window));
        GetClientRect(window, out var surface);
        var (extraWidth, extraHeight) = state.Layout?.Extra(window) ?? (0, 0);

        var contentSheet = Map(96, 48, WizardWidth, 256);
        contentSheet.Right = surface.Right;
        contentSheet.Bottom += extraHeight;

        var footerEdge = Map(0, 256, WizardWidth, 257);
        footerEdge.Top += extraHeight;
        footerEdge.Bottom += extraHeight;
        footerEdge.Right = surface.Right;

        int saved = SaveDC(context);
        if (saved == 0)
            return;
        try
        {
            // Base Mica-style neutral backdrop across header, navigation rail, and footer.
            Fill(surface, theme.Backdrop);

            // Signature Windows 11 Settings rounded top-left elevated content sheet.
            int sheetSaved = SaveDC(context);
            if (sheetSaved != 0)
            {
                IntersectClipRect(context, contentSheet.Left, contentSheet.Top, contentSheet.Right, contentSheet.Bottom);
                int sheetRadius = Math.Max(8, dpi * 10 / 96);
                nint layerBrush = CreateSolidBrush(theme.Layer);
                nint borderPen = CreatePen(0, 1, theme.Border);
                nint prevBrush = SelectObject(context, layerBrush);
                nint prevPen = SelectObject(context, borderPen);
                RoundRect(context, contentSheet.Left, contentSheet.Top,
                    contentSheet.Right + sheetRadius, contentSheet.Bottom + sheetRadius,
                    sheetRadius * 2, sheetRadius * 2);
                SelectObject(context, prevBrush);
                SelectObject(context, prevPen);
                DeleteObject(layerBrush);
                DeleteObject(borderPen);
                RestoreDC(context, sheetSaved);
            }

            // Footer hairline divider.
            Fill(footerEdge, theme.Border);

            DrawHeader(window, context);
            DrawSteps(window, context, state, dpi);

            if (state.Page == 0)
                DrawWelcomeSummary(window, context, state, dpi);
            else if (state.Page == 1)
                DrawLocationPage(window, context, state, dpi);
            else if (state.Page == 2)
            {
                if (state.Upgrade is null)
                    DrawOptionsPage(window, context, state, dpi);
                else
                    DrawUpgradeProgress(window, context, state, dpi, extraWidth);
            }
            else if (state.Page == 3)
                DrawFinishPage(window, context, state, dpi);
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

    private static void DrawHeader(nint window, nint context)
    {
        var icon = new WizardRect(16, 9, 44, 37);
        Map(window, ref icon);
        DrawProductIcon(context, icon);
    }

    private static void DrawSteps(nint window, nint context, WizardState state, int dpi)
    {
        var theme = state.Theme;
        for (int step = 0; step < 4; step++)
        {
            int top = 60 + step * 28;
            int center = top + 12;

            // WinUI 3 NavigationView selected pill + left vertical accent bar.
            if (step == state.Page)
            {
                var pill = new WizardRect(8, top, 90, top + 24);
                Map(window, ref pill);
                int pillRadius = Math.Max(4, dpi * 5 / 96);
                nint brush = CreateSolidBrush(theme.NavSelected);
                nint pen = CreatePen(0, 1, theme.NavSelected);
                nint prevB = SelectObject(context, brush), prevP = SelectObject(context, pen);
                RoundRect(context, pill.Left, pill.Top, pill.Right, pill.Bottom, pillRadius, pillRadius);
                SelectObject(context, prevB);
                SelectObject(context, prevP);
                DeleteObject(brush);
                DeleteObject(pen);

                // Signature 3px Fluent vertical accent indicator pill.
                int barWidth = Math.Max(3, dpi * 3 / 96);
                int barHeight = Math.Max(14, (pill.Bottom - pill.Top) * 52 / 100);
                int barTop = pill.Top + (pill.Bottom - pill.Top - barHeight) / 2;
                nint barBrush = CreateSolidBrush(theme.Accent);
                nint barPen = CreatePen(0, 1, theme.Accent);
                prevB = SelectObject(context, barBrush);
                prevP = SelectObject(context, barPen);
                RoundRect(context, pill.Left + 1, barTop, pill.Left + 1 + barWidth, barTop + barHeight, barWidth, barWidth);
                SelectObject(context, prevB);
                SelectObject(context, prevP);
                DeleteObject(barBrush);
                DeleteObject(barPen);
            }

            if (step < state.Page)
            {
                // Completed step: crisp accent checkmark.
                var first = new WizardRect(16, center, 19, center + 3);
                var second = new WizardRect(19, center + 3, 25, center - 3);
                Map(window, ref first);
                Map(window, ref second);
                DrawCheck(context, theme.Accent, 2 * dpi / 96f,
                    new(first.Left, first.Top), new(second.Left, second.Top), new(second.Right, second.Bottom));
            }
            else
            {
                bool active = step == state.Page;
                DrawMappedText(window, context, (step + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    15, top, 27, top + 24, active ? state.ProductFont : state.SmallFont,
                    active ? theme.Accent : theme.Muted, 0x00000025);
            }
        }
    }

    private static void DrawWelcomeSummary(nint window, nint context, WizardState state, int dpi)
    {
        var theme = state.Theme;
        bool isUpgrade = state.Upgrade is not null;
        var card = new WizardRect(114, 130, 422, isUpgrade ? 194 : 208);
        Map(window, ref card);
        int extraWidth = state.Layout?.Extra(window).Width ?? 0;
        card.Right += extraWidth;
        RoundedPanel(context, card, theme.Card, theme.Border, dpi, radiusPx: 6);

        if (isUpgrade)
        {
            DrawMappedText(window, context, state.Catalog["selectDirectory"], 128, 140, 408, 158,
                state.BodyFont, theme.Secondary, 0x00000024, growRight: extraWidth);
            DrawMappedText(window, context, state.Directory, 128, 160, 408, 184,
                state.BodyFont, theme.Ink, 0x00004024, growRight: extraWidth);
            return;
        }

        string version = $"{state.Catalog["wizardVersion"]} {state.Product.Version}   ·   {state.Catalog["publisher"]} {state.Product.Publisher}";
        string scope = $"{state.Catalog["currentUser"]}   ·   {state.Catalog["wizardPayload"]} {state.Bytes / 1048576d:N1} MiB";
        DrawMappedText(window, context, version, 128, 136, 408, 154, state.BodyFont, theme.Ink, 0x00000024, growRight: extraWidth);
        DrawMappedText(window, context, scope, 128, 154, 408, 170, state.SmallFont, theme.Secondary, 0x00000024, growRight: extraWidth);

        // Subtle card section divider above the language selector row.
        var divider = new WizardRect(126, 174, 410, 175);
        Map(window, ref divider);
        divider.Right += extraWidth;
        nint dividerBrush = CreateSolidBrush(theme.Border);
        FillRect(context, in divider, dividerBrush);
        DeleteObject(dividerBrush);
    }

    private static void DrawLocationPage(nint window, nint context, WizardState state, int dpi)
    {
        var theme = state.Theme;
        int extraWidth = state.Layout?.Extra(window).Width ?? 0;

        // Fluent 2 TextBox container with bottom accent bar.
        var field = new WizardRect(114, 128, 362, 149);
        Map(window, ref field);
        field.Right += extraWidth;
        bool focused = GetFocus() == GetDlgItem(window, WizardPath);
        DrawFluentInputFrame(context, field, theme, dpi, focused);

        // Fluent 2 InfoBar (informational or caution on directory conflict).
        var card = new WizardRect(114, 178, 422, 218);
        Map(window, ref card);
        card.Right += extraWidth;
        bool conflict = state.LocationConflict;
        RoundedPanel(context, card,
            conflict ? theme.CautionSoft : theme.InfoFill,
            conflict ? theme.Caution : theme.Border, dpi, radiusPx: 5);

        var badgeBox = new WizardRect(126, 191, 140, 205);
        Map(window, ref badgeBox);
        int badgeSize = Math.Min(badgeBox.Right - badgeBox.Left, badgeBox.Bottom - badgeBox.Top);
        int bx = (badgeBox.Left + badgeBox.Right - badgeSize) / 2;
        int by = (badgeBox.Top + badgeBox.Bottom - badgeSize) / 2;
        var badge = new WizardRect(bx, by, bx + badgeSize, by + badgeSize);
        uint badgeColor = conflict ? theme.Caution : theme.Accent;
        CircleMapped(context, badge, badgeColor, badgeColor);
        var badgeRect = new Rect(badge.Left, badge.Top, badge.Right, badge.Bottom);
        nint prevBadgeFont = state.SmallFont == 0 ? 0 : SelectObject(context, state.SmallFont);
        SetBkMode(context, 1);
        SetTextColor(context, theme.OnAccent);
        fixed (char* glyph = conflict ? "!" : "i")
            DrawText(context, glyph, 1, ref badgeRect, 0x00000825);
        if (prevBadgeFont != 0)
            SelectObject(context, prevBadgeFont);
    }

    private static void DrawOptionsPage(nint window, nint context, WizardState state, int dpi)
    {
        if (state.Options.Length == 0)
            return;
        var theme = state.Theme;
        var card = new WizardRect(114, 130, 422, (short)(146 + state.Options.Length * 22));
        Map(window, ref card);
        card.Right += state.Layout?.Extra(window).Width ?? 0;
        RoundedPanel(context, card, theme.Card, theme.Border, dpi, radiusPx: 6);
    }

    private static WizardRect UpgradeTrack => new(114, 138, 422, 142);

    private static void DrawUpgradeProgress(nint window, nint context, WizardState state, int dpi, int extraWidth)
    {
        var theme = state.Theme;
        var track = UpgradeTrack;
        Map(window, ref track);
        track.Right += extraWidth;
        int radius = Math.Max(3, (track.Bottom - track.Top) / 2);
        RoundedPanel(context, track, theme.Track, theme.Track, dpi, radiusPx: radius);
        if (state.DisplayedUpgradePercentage <= 0)
            return;
        track.Right = track.Left + (track.Right - track.Left) * state.DisplayedUpgradePercentage / 100;
        if (track.Right > track.Left)
            RoundedPanel(context, track, theme.Accent, theme.Accent, dpi, radiusPx: radius);
    }

    private static void DrawFinishPage(nint window, nint context, WizardState state, int dpi)
    {
        var theme = state.Theme;
        bool failed = state.Upgrade?.Failure is not null;
        if (state.CanLaunch && !failed)
        {
            var card = new WizardRect(114, 156, 422, 190);
            Map(window, ref card);
            card.Right += state.Layout?.Extra(window).Width ?? 0;
            RoundedPanel(context, card, theme.Card, theme.Border, dpi, radiusPx: 6);
        }

        uint fill = failed ? theme.CautionSoft : state.Preview ? theme.InfoFill : theme.SuccessSoft;
        uint ink = failed ? theme.Caution : state.Preview ? theme.Accent : theme.Success;
        var circleBox = new WizardRect(114, 68, 148, 102);
        Map(window, ref circleBox);
        int cSize = Math.Min(circleBox.Right - circleBox.Left, circleBox.Bottom - circleBox.Top);
        int cx = (circleBox.Left + circleBox.Right - cSize) / 2;
        int cy = (circleBox.Top + circleBox.Bottom - cSize) / 2;
        var circle = new WizardRect(cx, cy, cx + cSize, cy + cSize);
        CircleMapped(context, circle, fill, fill);

        if (failed || state.Preview)
        {
            var glyphRect = new Rect(circle.Left, circle.Top, circle.Right, circle.Bottom);
            nint prevFont = state.HeadingFont == 0 ? 0 : SelectObject(context, state.HeadingFont);
            SetBkMode(context, 1);
            SetTextColor(context, ink);
            fixed (char* glyph = failed ? "!" : "i")
                DrawText(context, glyph, 1, ref glyphRect, 0x00000825);
            if (prevFont != 0)
                SelectObject(context, prevFont);
        }
        else
        {
            DrawCheck(context, ink, 2 * dpi / 96f,
                new(cx + cSize * 28 / 100, cy + cSize * 52 / 100),
                new(cx + cSize * 44 / 100, cy + cSize * 68 / 100),
                new(cx + cSize * 73 / 100, cy + cSize * 34 / 100));
        }
    }

    private static void DrawFluentInputFrame(nint context, WizardRect bounds, InstallerTheme.Palette theme, int dpi, bool focused)
    {
        int radius = Math.Max(4, dpi * 5 / 96);
        nint brush = CreateSolidBrush(theme.Card);
        nint pen = CreatePen(0, 1, theme.ControlBorder);
        nint prevB = SelectObject(context, brush);
        nint prevP = SelectObject(context, pen);
        RoundRect(context, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, radius, radius);
        SelectObject(context, prevB);
        SelectObject(context, prevP);
        DeleteObject(brush);
        DeleteObject(pen);

        // Signature Fluent 2 bottom accent line (1px muted at rest, 2px Accent when focused).
        int inset = Math.Max(2, radius / 2);
        int thickness = focused ? Math.Max(2, dpi * 2 / 96) : Math.Max(1, dpi / 96);
        var accentBar = new WizardRect(bounds.Left + inset, bounds.Bottom - thickness, bounds.Right - inset, bounds.Bottom);
        nint accentBrush = CreateSolidBrush(focused ? theme.Accent : theme.InputRestBottom);
        FillRect(context, in accentBar, accentBrush);
        DeleteObject(accentBrush);
    }

    private static void RoundedPanel(nint context, WizardRect bounds, uint fill, uint border, int dpi, int radiusPx = 6)
    {
        nint brush = CreateSolidBrush(fill), pen = CreatePen(0, 1, border);
        nint previousBrush = SelectObject(context, brush), previousPen = SelectObject(context, pen);
        int radius = Math.Max(4, dpi * radiusPx / 96);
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

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("gdi32.dll")]
    private static partial int IntersectClipRect(nint context, int left, int top, int right, int bottom);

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
