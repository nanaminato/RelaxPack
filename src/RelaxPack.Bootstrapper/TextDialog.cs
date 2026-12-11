using System.ComponentModel;
using System.Runtime.InteropServices;
using RelaxPack.Core;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private const ushort AcceptId = 1;
    private const ushort DeclineId = 2;
    private const ushort SkipId = 3;
    private const ushort DocumentId = 100;
    private const ushort CaptionId = 101;
    private const ushort ProductNameId = 103;
    private const ushort LanguageBodyId = 104;
    private const ushort LanguageBrandId = 105;
    private const int ChoiceResultBase = 1000;

    public static bool ShowLicense(string title, string text, string heading, string accept, string decline) =>
        Show(title, text.ReplaceLineEndings("\r\n"), heading, accept, decline, null) == AcceptId;

    public static bool ConfirmOperation(string title, string details, string heading, string action, string cancel) =>
        Show(title, details.ReplaceLineEndings("\r\n"), heading, action, cancel, null, focusDecline: true) == AcceptId;

    public static string? ChooseMaintenance(string title, string details, string heading, string repair, string reinstall, string cancel) =>
        Show(title, details.ReplaceLineEndings("\r\n"), heading, repair, cancel, null, skip: reinstall, focusDecline: true) switch
        {
            AcceptId => "repair",
            SkipId => "install",
            _ => null
        };

    public static bool OfferLaunch(string title, string details, string heading, string launch, string close) =>
        Show(title, details.ReplaceLineEndings("\r\n"), heading, launch, close, null, focusDecline: true) == AcceptId;

    public static void Notify(string title, string heading, string details, string close, nint owner = 0) =>
        Show(title, details.ReplaceLineEndings("\r\n"), heading, null, close, null, focusDecline: true, owner: owner);

    public static bool ChooseComponent(string title, string details, string heading, string include, string skip,
        string cancel, bool selected) => Show(title, details.ReplaceLineEndings("\r\n"), heading, include, cancel,
            null, skip: skip, includeByDefault: selected) switch
    {
        AcceptId => true,
        SkipId => false,
        _ => throw new OperationCanceledException()
    };

    public static string? ChooseDirectory(string title, string path, string heading, string accept, string decline, string browse, bool classicPicker) =>
        RunDialogOnSta(() => ShowDirectory(title, path, heading, accept, decline, browse, classicPicker));

    private static string? ShowDirectory(string title, string path, string heading, string accept, string decline, string browse, bool classicPicker)
    {
        var edited = new char[32768];
        return Show(title, path, heading, accept, decline, edited, skip: browse, classicPicker: classicPicker) == AcceptId
            ? new string(edited, 0, Array.IndexOf(edited, '\0')) : null;
    }

    public static int ChooseLanguage(string title, string heading, string body, string brand, string accept, string decline,
        string[] options, int selected)
    {
        var choices = GCHandle.Alloc(options);
        try
        {
            nint result = Show(title, "", heading, accept, decline, null, GCHandle.ToIntPtr(choices), selected,
                language: true, languageBody: body, languageBrand: brand);
            return result >= ChoiceResultBase ? (int)result - ChoiceResultBase : -1;
        }
        finally { choices.Free(); }
    }

    private static nint Show(string title, string text, string heading, string? accept, string decline, char[]? edited,
        nint choices = 0, int selected = 0, string? skip = null, bool includeByDefault = false, bool focusDecline = false,
        bool language = false, string languageBody = "", string languageBrand = "", bool classicPicker = false, nint owner = 0)
    {
        bool shortText = text.Length <= 320 && text.Count(character => character == '\n') <= 7;
        byte[] template = BuildTemplate(title, heading, accept, decline, editable: edited is not null, choose: choices != 0,
            skip, includeByDefault, focusDecline, shortText, language, languageBody, languageBrand, out short footerTopDlu);
        var theme = InstallerTheme.Current;
        fixed (char* content = text)
        fixed (char* destination = edited)
        fixed (byte* layout = template)
        {
            nint module = GetModuleHandle(0);
            const uint imageIcon = 1;
            const int smallIconWidth = 49, smallIconHeight = 50;
            nint smallIcon = LoadImage(module, Bundle.InstallerIconResourceId, imageIcon,
                GetSystemMetrics(smallIconWidth), GetSystemMetrics(smallIconHeight), 0);
            nint largeIcon = LoadImage(module, Bundle.InstallerIconResourceId, imageIcon, 64, 64, 0);
            nint backdropBrush = CreateSolidBrush(theme.Backdrop);
            nint layerBrush = CreateSolidBrush(theme.Layer);
            nint cardBrush = CreateSolidBrush(theme.Card);
            try
            {
                var documentData = new DocumentData((nint)content, text.Length, (nint)destination, edited?.Length ?? 0,
                    choices, selected, smallIcon, largeIcon, 0, 0, 0, 0, 0,
                    backdropBrush, layerBrush, cardBrush,
                    focusDecline || accept is null ? DeclineId : !includeByDefault && skip is not null && edited is null ? SkipId : AcceptId,
                    language, classicPicker, footerTopDlu, theme, 0);
                nint result = DialogBoxIndirectParam(module, layout, owner, &HandleMessage, (nint)(&documentData));
                if (result == -1)
                    throw new IOException("Could not open the installer dialog.", new Win32Exception(Marshal.GetLastPInvokeError()));
                if (result == -2)
                    throw new IOException("Could not read or display the complete installer dialog text.");
                return result;
            }
            finally
            {
                if (smallIcon != 0)
                    DestroyIcon(smallIcon);
                if (largeIcon != 0)
                    DestroyIcon(largeIcon);
                foreach (nint brush in new[] { backdropBrush, layerBrush, cardBrush })
                    if (brush != 0)
                        DeleteObject(brush);
            }
        }
    }

    private record struct DocumentData(nint Contents, int Length, nint Destination, int Capacity, nint Choices,
        int Selected, nint SmallIcon, nint LargeIcon, nint HeadingFont, nint ProductFont, nint BodyFont, nint SmallFont,
        nint ButtonFont, nint BackdropBrush, nint LayerBrush, nint CardBrush,
        ushort DefaultAction, bool Language, bool ClassicPicker, short FooterTopDlu, InstallerTheme.Palette Theme, nint Layout);

    private static byte[] BuildTemplate(string title, string heading, string? accept, string decline, bool editable, bool choose,
        string? skip, bool includeByDefault, bool focusDecline, bool shortText, bool language, string languageBody,
        string languageBrand, out short footerTopDlu)
    {
        const uint dialogStyle = 0x80C80000; // WS_POPUP | WS_CAPTION | WS_SYSMENU
        const uint centerWithFont = 0x0840; // DS_CENTER | DS_SETFONT
        const uint control = 0x50000000; // WS_CHILD | WS_VISIBLE
        const uint tabStop = 0x00010000;
        const uint pathEdit = 0x00000080; // ES_AUTOHSCROLL
        const ushort staticClass = 0x0082;
        const ushort editClass = 0x0081;
        const ushort buttonClass = 0x0080;
        const ushort comboBoxClass = 0x0085;
        const uint dropDownList = 0x00200003; // WS_VSCROLL | CBS_DROPDOWNLIST
        const short actionHeight = 20;

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(dialogStyle | centerWithFont | ResizableDialog);
        writer.Write(0u);

        if (language)
        {
            const short languageWidth = 260, languageHeight = 192, languageInset = 18;
            footerTopDlu = 152;
            writer.Write((ushort)7);
            Bounds(0, 0, languageWidth, languageHeight);
            writer.Write((ushort)0); // No menu, use the standard dialog class.
            writer.Write((ushort)0);
            WriteText(title);
            writer.Write((ushort)9);
            WriteText("Segoe UI");

            Item(control | 0x80 | 0x4000, 0, 52, 10, 190, 18, ProductNameId, staticClass, title);
            Item(control | 0x80 | 0x4000, 0, 52, 28, 190, 14, LanguageBrandId, staticClass, languageBrand);
            Item(control | 0x80, 0, languageInset, 62, 224, 22, CaptionId, staticClass, heading);
            Item(control | 0x80, 0, languageInset, 86, 224, 18, LanguageBodyId, staticClass, languageBody);
            Item(control | tabStop | dropDownList, 0, languageInset, 112, 224, 104, DocumentId, comboBoxClass, "");
            ActionButton(control | tabStop, 112, 162, 62, AcceptId, accept ?? "");
            ActionButton(control | tabStop, 180, 162, 62, DeclineId, decline);
            return buffer.ToArray();
        }

        int actionCount = 1 + (accept is null ? 0 : 1) + (skip is null ? 0 : 1);
        writer.Write((ushort)(3 + actionCount));
        bool singleInput = editable || choose;
        const short width = 264, inset = 18, contentTop = 78;
        const short contentWidth = width - 2 * inset;
        short contentHeight = editable ? (short)16 : choose ? (short)18 : shortText ? (short)92 : (short)136;
        footerTopDlu = (short)(contentTop + contentHeight + 16);
        short height = (short)(footerTopDlu + 40);
        Bounds(0, 0, width, height);
        writer.Write((ushort)0); // No menu, use the standard dialog class.
        writer.Write((ushort)0);
        WriteText(title);
        writer.Write((ushort)9);
        WriteText("Segoe UI");

        short buttonY = (short)(footerTopDlu + 10);
        const short declineWidth = 58, acceptWidth = 72, skipWidth = 62, gap = 8;
        short declineX = (short)(width - inset - declineWidth);
        short primaryX = skip is not null ? (short)(inset + skipWidth + gap) : (short)(declineX - gap - acceptWidth);
        short skipX = inset;
        uint declineStyle = control | tabStop | (!singleInput && skip is null ? 1u : 0);
        // Keep cancellation focused for confirmation pages.
        if (focusDecline)
            ActionButton(declineStyle, declineX, buttonY, declineWidth, DeclineId, decline);
        Item(control | 0x80 | 0x4000, 0, 46, 13, (short)(width - inset - 46), 18,
            ProductNameId, staticClass, title);
        Item(control | 0x80, 0, inset, 52, contentWidth, 22, CaptionId, staticClass, heading);
        if (choose)
            Item(control | tabStop | dropDownList, 0, inset, contentTop, contentWidth, 104, DocumentId, comboBoxClass, "");
        else
            Item(control | tabStop | (editable ? pathEdit : WrappedMessage),
                0, (short)(inset + 4), contentTop, (short)(contentWidth - 8), contentHeight, DocumentId, editClass, "");
        if (editable && skip is not null)
            ActionButton(control | tabStop, skipX, buttonY, skipWidth, SkipId, skip);
        if (accept is not null)
            ActionButton(control | tabStop | (singleInput || includeByDefault ? 1u : 0),
                primaryX, buttonY, acceptWidth, AcceptId, accept);
        if (!editable && skip is not null)
            ActionButton(control | tabStop | (includeByDefault ? 0u : 1),
                skipX, buttonY, skipWidth, SkipId, skip);
        if (!focusDecline)
            ActionButton(declineStyle, declineX, buttonY, declineWidth, DeclineId, decline);
        return buffer.ToArray();

        void ActionButton(uint style, short x, short y, short buttonWidth, ushort id, string text) =>
            Item((style & ~0xFu) | 0xBu, 0, x, y, buttonWidth, actionHeight, id, buttonClass, text); // BS_OWNERDRAW

        void Bounds(short x, short y, short width, short height)
        {
            writer.Write(x);
            writer.Write(y);
            writer.Write(width);
            writer.Write(height);
        }

        void WriteText(string value)
        {
            foreach (char character in value)
                writer.Write((ushort)character);
            writer.Write((ushort)0);
        }

        void Item(uint style, uint extended, short x, short y, short width, short height, ushort id, ushort windowClass, string text)
        {
            while (buffer.Position % 4 != 0)
                writer.Write((byte)0);
            writer.Write(style);
            writer.Write(extended);
            Bounds(x, y, width, height);
            writer.Write(id);
            writer.Write(ushort.MaxValue);
            writer.Write(windowClass);
            WriteText(text);
            writer.Write((ushort)0); // No creation data.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint HandleMessage(nint window, uint message, nint wParam, nint lParam)
    {
        const uint initDialog = 0x0110;
        const uint command = 0x0111;
        const uint close = 0x0010;
        const uint ncDestroy = 0x0082;
        const uint setFont = 0x0030;
        const uint setText = 0x000C;
        const uint getText = 0x000D;
        const uint getTextLength = 0x000E;
        const uint setTextLimit = 0x00C5;
        const uint addChoice = 0x0143;
        const uint getChoice = 0x0147;
        const uint setChoice = 0x014E;
        const uint setIcon = 0x0080;
        const uint eraseBackground = 0x0014;
        const uint paint = 0x000F;
        const uint drawItem = 0x002B;
        int dialogUser = 2 * sizeof(nint); // DWLP_USER
        if (message is ResizeMessage or MinimumSizeMessage)
        {
            var data = (DocumentData*)GetWindowLongPtr(window, dialogUser);
            if (data is not null && data->Layout != 0)
            {
                var layout = (DialogLayout)GCHandle.FromIntPtr(data->Layout).Target!;
                if (message == MinimumSizeMessage)
                {
                    layout.SetMinimum(lParam);
                    SetWindowLongPtr(window, 0, 0);
                    return 1;
                }
                if (wParam != 1)
                {
                    layout.Apply(window);
                    InvalidateRect(window, 0, true);
                }
            }
            return 0;
        }
        if (message == drawItem)
        {
            var drawData = (DocumentData*)GetWindowLongPtr(window, dialogUser);
            if (TryDrawAction(window, lParam, palette: drawData is not null ? drawData->Theme : null))
                return 1;
        }
        if (message == eraseBackground)
        {
            var eraseData = (DocumentData*)GetWindowLongPtr(window, dialogUser);
            if (eraseData is not null)
            {
                PaintDialogChrome(window, wParam, eraseData);
                return 1;
            }
        }
        if (message == paint)
        {
            var paintData = (DocumentData*)GetWindowLongPtr(window, dialogUser);
            if (paintData is not null)
            {
                BeginPaint(window, out PaintState state);
                try { PaintDialogChrome(window, state.Context, paintData); }
                finally { EndPaint(window, in state); }
                return 0;
            }
        }
        const uint colorDialog = 0x0136, colorStatic = 0x0138, colorEdit = 0x0133, colorListBox = 0x0134;
        if (message is colorDialog or colorStatic or colorEdit or colorListBox)
        {
            var colorData = (DocumentData*)GetWindowLongPtr(window, dialogUser);
            if (colorData is null)
            {
                SetBkColor(wParam, GetSysColor(5));
                SetTextColor(wParam, GetSysColor(8));
                return GetSysColorBrush(5);
            }
            var theme = colorData->Theme;
            if (message is colorEdit or colorListBox)
            {
                SetBkMode(wParam, 2);
                SetBkColor(wParam, theme.Card);
                SetTextColor(wParam, theme.Ink);
                return colorData->CardBrush;
            }
            if (message == colorStatic)
            {
                int controlId = (int)GetDlgCtrlID(lParam);
                if (controlId == DocumentId)
                {
                    // Read-only edit controls send WM_CTLCOLORSTATIC instead of WM_CTLCOLOREDIT.
                    SetBkMode(wParam, 2);
                    SetBkColor(wParam, theme.Card);
                    SetTextColor(wParam, theme.Ink);
                    return colorData->CardBrush;
                }
                SetBkMode(wParam, 1);
                SetTextColor(wParam, controlId switch
                {
                    ProductNameId or CaptionId => theme.Ink,
                    LanguageBrandId or LanguageBodyId => theme.Secondary,
                    _ => theme.Ink
                });
                return GetStockObject(5);
            }
            SetBkMode(wParam, 2);
            SetBkColor(wParam, theme.Backdrop);
            SetTextColor(wParam, theme.Ink);
            return colorData->BackdropBrush;
        }
        if (message == initDialog)
        {
            var data = *(DocumentData*)lParam;
            SetWindowLongPtr(window, dialogUser, lParam);
            InstallerTheme.ApplyWindowChrome(window, data.Theme);
            InstallerTheme.ApplyControlTheme(GetDlgItem(window, DocumentId), data.Theme.IsDark);

            Anchor documentAnchor = Anchor.Width;
            if (data.Capacity == 0 && data.Choices == 0)
                documentAnchor |= Anchor.Height;
            if (data.Choices != 0)
                documentAnchor |= Anchor.Dropdown;
            var layout = new DialogLayout(window, (DocumentId, documentAnchor),
                (CaptionId, Anchor.Width), (ProductNameId, Anchor.Width), (LanguageBrandId, Anchor.Width),
                (LanguageBodyId, Anchor.Width), (SkipId, Anchor.Bottom),
                (AcceptId, Anchor.Right | Anchor.Bottom), (DeclineId, Anchor.Right | Anchor.Bottom));
            ((DocumentData*)lParam)->Layout = GCHandle.ToIntPtr(GCHandle.Alloc(layout));
            const uint setDefaultId = 0x0401;
            SendMessage(window, setDefaultId, data.DefaultAction, 0);
            uint dpi = GetDpiForWindow(window);
            string fontFace = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
            {
                "zh" => "Microsoft YaHei UI",
                "ja" => "Yu Gothic UI",
                _ => "Segoe UI"
            };
            nint headingFont = CreateUiFont(14, 600, dpi, fontFace);
            if (headingFont != 0)
            {
                ((DocumentData*)lParam)->HeadingFont = headingFont;
                SendDlgItemMessage(window, CaptionId, setFont, headingFont, 1);
            }
            nint productFont = CreateUiFont(12, 600, dpi, fontFace);
            if (productFont != 0)
            {
                ((DocumentData*)lParam)->ProductFont = productFont;
                SendDlgItemMessage(window, ProductNameId, setFont, productFont, 1);
            }
            nint bodyFont = CreateUiFont(10, 400, dpi, fontFace);
            if (bodyFont != 0)
            {
                ((DocumentData*)lParam)->BodyFont = bodyFont;
                SendDlgItemMessage(window, DocumentId, setFont, bodyFont, 1);
                if (data.Language)
                    SendDlgItemMessage(window, LanguageBodyId, setFont, bodyFont, 1);
            }
            nint smallFont = CreateUiFont(9, 400, dpi, fontFace);
            if (smallFont != 0)
            {
                ((DocumentData*)lParam)->SmallFont = smallFont;
                if (data.Language)
                    SendDlgItemMessage(window, LanguageBrandId, setFont, smallFont, 1);
            }
            nint buttonFont = CreateUiFont(9, 400, dpi, fontFace);
            if (buttonFont != 0)
            {
                ((DocumentData*)lParam)->ButtonFont = buttonFont;
                foreach (int id in new[] { AcceptId, DeclineId, SkipId })
                    SendDlgItemMessage(window, id, setFont, buttonFont, 1);
            }
            if (data.SmallIcon != 0)
                SendMessage(window, setIcon, 0, data.SmallIcon);
            if (data.LargeIcon != 0)
                SendMessage(window, setIcon, 1, data.LargeIcon);
            if (data.Choices != 0)
            {
                var options = (string[])GCHandle.FromIntPtr(data.Choices).Target!;
                foreach (string option in options)
                    fixed (char* label = option)
                        if (SendDlgItemMessage(window, DocumentId, addChoice, 0, (nint)label) < 0)
                        {
                            EndDialog(window, -2);
                            return 1;
                        }
                if (SendDlgItemMessage(window, DocumentId, setChoice, data.Selected, 0) < 0)
                    EndDialog(window, -2);
                return 1;
            }
            if (data.Capacity != 0)
                SendDlgItemMessage(window, DocumentId, setTextLimit, data.Capacity - 1, 0);
            nint textMargin = (nint)Math.Max(4, (int)dpi * 6 / 96);
            SendDlgItemMessage(window, DocumentId, 0x00D3, 3, textMargin | (textMargin << 16)); // EM_SETMARGINS
            if (SendDlgItemMessage(window, DocumentId, setText, 0, data.Contents) == 0
                || SendDlgItemMessage(window, DocumentId, getTextLength, 0, 0) != data.Length)
                EndDialog(window, -2);
            return 1;
        }
        if (message == ncDestroy)
        {
            var data = (DocumentData*)GetWindowLongPtr(window, dialogUser);
            if (data is not null)
            {
                foreach (nint font in new[] { data->HeadingFont, data->ProductFont, data->BodyFont, data->SmallFont, data->ButtonFont })
                    if (font != 0)
                        DeleteObject(font);
                if (data->Layout != 0)
                    GCHandle.FromIntPtr(data->Layout).Free();
                SetWindowLongPtr(window, dialogUser, 0);
            }
            return 0;
        }
        if (message == close)
        {
            EndDialog(window, DeclineId);
            return 1;
        }
        if (message == command)
        {
            int commandId = (int)wParam & 0xffff;
            int notification = (int)((long)wParam >> 16) & 0xffff;
            if (commandId == DocumentId && notification is 0x0100 or 0x0200) // EN_SETFOCUS / EN_KILLFOCUS
            {
                InvalidateRect(window, 0, false);
                return 0;
            }
            if (wParam == AcceptId || wParam == DeclineId || wParam == SkipId)
            {
                var data = *(DocumentData*)GetWindowLongPtr(window, dialogUser);
                if (wParam == SkipId && data.Capacity != 0)
                {
                    string original = new((char*)data.Contents, 0, data.Length);
                    bool chosen = data.ClassicPicker
                        ? FolderPicker.TrySelect(window, (char*)data.Destination, (uint)data.Capacity)
                        : FolderPicker.TrySelectModern(window, Path.GetDirectoryName(original), (char*)data.Destination, (uint)data.Capacity);
                    if (chosen)
                    {
                        string leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(original));
                        string candidate = Path.Join(new string((char*)data.Destination), leaf);
                        if (candidate.Length < data.Capacity)
                            fixed (char* path = candidate)
                                SendDlgItemMessage(window, DocumentId, setText, 0, (nint)path);
                    }
                    return 1;
                }
                if (wParam == AcceptId)
                {
                    if (data.Choices != 0)
                    {
                        nint index = SendDlgItemMessage(window, DocumentId, getChoice, 0, 0);
                        wParam = index >= 0 ? ChoiceResultBase + index : -2;
                    }
                    else if (data.Capacity != 0)
                    {
                        nint length = SendDlgItemMessage(window, DocumentId, getTextLength, 0, 0);
                        if (length >= data.Capacity || SendDlgItemMessage(window, DocumentId, getText, data.Capacity, data.Destination) != length)
                            wParam = -2;
                    }
                }
                EndDialog(window, wParam);
                return 1;
            }
        }
        return 0;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial nint GetModuleHandle(nint moduleName);

    [LibraryImport("user32.dll", EntryPoint = "LoadImageW")]
    private static partial nint LoadImage(nint module, nint name, uint type, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetSysColor(int index);

    [LibraryImport("user32.dll")]
    private static partial nint GetSysColorBrush(int index);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetBkColor(nint context, uint color);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetTextColor(nint context, uint color);

    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFont(int height, int width, int escapement, int orientation, int weight,
        uint italic, uint underline, uint strikeOut, uint charset, uint outputPrecision, uint clipPrecision,
        uint quality, uint pitchAndFamily, string face);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint handle);

    [LibraryImport("user32.dll")]
    private static partial int DestroyIcon(nint icon);

    private static nint CreateUiFont(int points, int weight, uint dpi, string face) =>
        CreateFont(-(int)((points * Math.Max(dpi, 96u) + 36) / 72), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, face);

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintState
    {
        public nint Context;
        public int Erase;
        public Rect PaintRectangle;
        public int Restore;
        public int Incremental;
        public uint Reserved;
    }

    [LibraryImport("user32.dll")]
    private static partial nint BeginPaint(nint window, out PaintState state);

    [LibraryImport("user32.dll")]
    private static partial int EndPaint(nint window, in PaintState state);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "DialogBoxIndirectParamW", SetLastError = true)]
    private static partial nint DialogBoxIndirectParam(nint module, byte* layout, nint owner,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> handler, nint parameter);

    [LibraryImport("user32.dll", EntryPoint = "SendDlgItemMessageW")]
    private static partial nint SendDlgItemMessage(nint window, int controlId, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll")]
    private static partial int EndDialog(nint window, nint result);
}
