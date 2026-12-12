using System.Runtime.InteropServices;
using RelaxPack.Core;
using RelaxPack.Localization;
using RelaxPack.Windows;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    internal sealed record WizardOption(string Id, string Label, bool Selected, Func<string, string>? LocalizedLabel = null)
    {
        public string For(string language) => LocalizedLabel?.Invoke(language) ?? Label;
    }
    internal sealed record WizardSelection(string Directory, string[]? Components, string Language);
    internal sealed record LanguageChoice(string Tag, string Label);
    private const short FooterButtonWidth = 52, WizardButtonHeight = 20, FooterButtonTop = 266;
    private const short FooterBackLeft = 254, FooterNextLeft = 312, FooterRightLeft = 370;
    private const ushort WizardPath = 200, WizardBrowse = 201, WizardLaunch = 202, WizardLanguage = 205;
    private const ushort WizardTitle = 210, WizardBody = 211, WizardDetail = 212, WizardRail = 220, WizardOptionBase = 240;
    private const ushort WizardFinishTitle = 213, WizardFinishBody = 214, WizardHint = 215, WizardFooter = 216;
    private const ushort WizardLanguageLabel = 217;
    private const int BackId = 3;
    private const short WizardWidth = 440, WizardHeight = 296;

    private sealed class WizardState(string title, Product product, Catalog catalog, string directory, WizardOption[] options,
        long bytes, bool preview, bool complete, bool canLaunch, Func<string, string>? validate,
        LanguageChoice[]? languages = null, string? selectedLanguage = null, Func<string, Catalog>? createCatalog = null, bool classicPicker = false)
    {
        public readonly string Title = title;
        public readonly Product Product = product;
        public Catalog Catalog = catalog;
        public readonly WizardOption[] Options = options;
        public readonly long Bytes = bytes;
        public readonly bool Preview = preview, CanLaunch = canLaunch, ClassicPicker = classicPicker;
        public readonly Func<string, string>? Validate = validate;
        public readonly LanguageChoice[] Languages = languages ?? [];
        public readonly Func<string, Catalog>? CreateCatalog = createCatalog;
        public readonly InstallerTheme.Palette Theme = InstallerTheme.Current;
        public string SelectedLanguage = selectedLanguage ?? catalog.DefaultLanguage;
        public string Directory = directory;
        public bool[] Selected = options.Select(option => option.Selected).ToArray();
        public bool LaunchSelected;
        public bool LocationConflict;
        public WizardUpgrade? Upgrade;
        public DialogLayout? Layout;
        public int DisplayedUpgradePercentage = -1;
        public int Page = complete ? 3 : 0;
        public nint Icon, HeadingFont, ProductFont, FinishFont, BodyFont, SmallFont, RailFont, RailActiveFont, ButtonFont, PathFont;
        public nint BackdropBrush, LayerBrush, CardBrush, InfoBrush, CautionBrush;
    }

    public static WizardSelection? RunInstallWizard(string title, Product product, Catalog catalog, string directory,
        WizardOption[] options, long bytes, bool preview, bool canLaunch, Func<string, string> validate,
        LanguageChoice[]? languages = null, int languageIndex = 0, Func<string, Catalog>? createCatalog = null,
        bool classicPicker = false, bool initialDirectoryConflict = false)
    {
        var available = languages ?? [];
        string initial = available.Length == 0 ? catalog.DefaultLanguage
            : available[Math.Clamp(languageIndex, 0, available.Length - 1)].Tag;
        var state = new WizardState(title, product, catalog, directory, options, bytes, preview, false, canLaunch, validate,
            available, initial, createCatalog, classicPicker) { LocationConflict = initialDirectoryConflict };
        return ShowWizard(state) == AcceptId
            ? new(state.Directory, state.Options.Where((_, index) => state.Selected[index]).Select(option => option.Id).ToArray(),
                state.SelectedLanguage)
            : null;
    }

    public static bool FinishInstallWizard(string title, Product product, Catalog catalog, string directory, bool canLaunch) =>
        ShowWizard(new(title, product, catalog, directory, [], 0, false, true, canLaunch, null)) == SkipId;

    private static nint ShowWizard(WizardState state) => RunDialogOnSta(() => RunWizard(state));

    private static T RunDialogOnSta<T>(Func<T> show)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();

        var completed = new TaskCompletionSource<T>();
        var thread = new Thread(() =>
        {
            try { completed.SetResult(show()); }
            catch (Exception error) { completed.SetException(error); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completed.Task.GetAwaiter().GetResult();
    }

    private static nint RunWizard(WizardState state)
    {
        byte[] template = WizardTemplate(state);
        var handle = GCHandle.Alloc(state);
        nint module = GetModuleHandle(0);
        state.BackdropBrush = CreateSolidBrush(state.Theme.Backdrop);
        state.LayerBrush = CreateSolidBrush(state.Theme.Layer);
        state.CardBrush = CreateSolidBrush(state.Theme.Card);
        state.InfoBrush = CreateSolidBrush(state.Theme.InfoFill);
        state.CautionBrush = CreateSolidBrush(state.Theme.CautionSoft);
        try
        {
            fixed (byte* layout = template)
            {
                nint result = DialogBoxIndirectParam(module, layout, 0, &WizardMessage, GCHandle.ToIntPtr(handle));
                if (result == -1)
                    throw new IOException("Could not open the installation wizard.");
                return result;
            }
        }
        finally
        {
            if (state.Icon != 0) DestroyIcon(state.Icon);
            foreach (nint font in new[]
                     {
                         state.HeadingFont, state.ProductFont, state.FinishFont, state.BodyFont, state.SmallFont,
                         state.RailFont, state.RailActiveFont, state.ButtonFont, state.PathFont
                     })
                if (font != 0)
                    DeleteObject(font);
            foreach (nint brush in new[] { state.BackdropBrush, state.LayerBrush, state.CardBrush, state.InfoBrush, state.CautionBrush })
                if (brush != 0)
                    DeleteObject(brush);
            handle.Free();
        }
    }

    private static byte[] WizardTemplate(WizardState state)
    {
        const uint control = 0x50000000, tab = 0x10000, noPrefix = 0x80, ownerDraw = 0xB;
        const ushort text = 0x82, button = 0x80, edit = 0x81, combo = 0x85;
        const uint dropDownList = 0x00200003;
        const short width = WizardWidth, height = WizardHeight;
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(0x80C80840u | ResizableDialog);
        writer.Write(0u);
        writer.Write((ushort)(21 + state.Options.Length));
        Box(0, 0, width, height);
        writer.Write(0u);
        string windowTitle = state.Preview
            ? $"{state.Catalog["previewTitle"]} — {state.Title} {state.Catalog["setupTitleSuffix"]}"
            : $"{state.Title} {state.Catalog["setupTitleSuffix"]}";
        WriteText(windowTitle);
        writer.Write((ushort)9);
        WriteText("Segoe UI");
        for (int index = 0; index < 4; index++)
            Item(control | noPrefix | 0x200, 0, 31, (short)(62 + index * 28), 56, 20,
                (ushort)(WizardRail + index), text, "");
        Item(control | noPrefix | 0x4000, 0, 52, 9, 368, 18, ProductNameId, text, state.Product.Name);
        Item(control | noPrefix | 0x4000, 0, 52, 27, 368, 14, CaptionId, text,
            $"{state.Catalog["wizardVersion"]} {state.Product.Version}  ·  {state.Catalog["publisher"]}: {state.Product.Publisher}");
        Item(control | noPrefix, 0, 114, 66, 308, 24, WizardTitle, text, "");
        Item(control | noPrefix, 0, 114, 94, 308, 30, WizardBody, text, "");
        Item(control | noPrefix | 0x200, 0, 148, 183, 264, 30, WizardHint, text, "");
        Item(control | noPrefix | 0x200, 0, 128, 177, 280, 15, WizardLanguageLabel, text, "");
        Item(control | tab | dropDownList, 0, 128, 194, 280, 120, WizardLanguage, combo, "");
        Item(control | noPrefix, 0, 114, 154, 308, 16, WizardDetail, text, "");
        Item(control | noPrefix, 0, 160, 68, 262, 24, WizardFinishTitle, text, "");
        Item(control | tab | WrappedMessage, 0, 160, 96, 262, 52, WizardFinishBody, edit, "");
        Item(control | tab | 0x84, 0, 118, 131, 240, 14, WizardPath, edit, "");
        Item(control | tab | ownerDraw, 0, 368, 128, 54, 21, WizardBrowse, button, state.Catalog["wizardBrowse"]);
        Item(control | tab | ownerDraw, 0, 124, 164, 288, 18, WizardLaunch, button, state.Catalog["launchInstalled"]);
        Item(control | tab | ownerDraw, 0, FooterBackLeft, FooterButtonTop, FooterButtonWidth, WizardButtonHeight, SkipId, button, state.Catalog["wizardBack"]);
        Item(control | tab | ownerDraw, 0, FooterNextLeft, FooterButtonTop, FooterButtonWidth, WizardButtonHeight, AcceptId, button, state.Catalog["wizardNext"]);
        Item(control | tab | ownerDraw, 0, FooterRightLeft, FooterButtonTop, FooterButtonWidth, WizardButtonHeight, DeclineId, button, state.Catalog["cancelButton"]);
        Item(control | noPrefix | 0x200, 0, 16, 268, 226, 16, WizardFooter, text, "");
        for (int index = 0; index < state.Options.Length; index++)
            Item(control | tab | ownerDraw, 0, 124, (short)(138 + index * 22), 288, 18,
                (ushort)(WizardOptionBase + index), button, state.Options[index].Label);
        return buffer.ToArray();

        void Box(short x, short y, short w, short h)
        {
            writer.Write(x); writer.Write(y); writer.Write(w); writer.Write(h);
        }

        void WriteText(string value)
        {
            foreach (char ch in value)
                writer.Write((ushort)ch);
            writer.Write((ushort)0);
        }

        void Item(uint style, uint exStyle, short x, short y, short w, short h, ushort id, ushort kind, string label)
        {
            while (buffer.Position % 4 != 0)
                writer.Write((byte)0);
            writer.Write(style); writer.Write(exStyle);
            Box(x, y, w, h);
            writer.Write(id); writer.Write(ushort.MaxValue); writer.Write(kind);
            WriteText(label);
            writer.Write((ushort)0);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint WizardMessage(nint window, uint message, nint wParam, nint lParam)
    {
        int slot = 2 * sizeof(nint);
        if (message == 0x0110)
        {
            SetWindowLongPtr(window, slot, lParam);
            var state = (WizardState)GCHandle.FromIntPtr(lParam).Target!;
            InstallerTheme.ApplyWindowChrome(window, state.Theme);
            InstallerTheme.ApplyControlTheme(GetDlgItem(window, WizardPath), state.Theme.IsDark);
            InstallerTheme.ApplyControlTheme(GetDlgItem(window, WizardLanguage), state.Theme.IsDark);
            InstallerTheme.ApplyControlTheme(GetDlgItem(window, WizardFinishBody), state.Theme.IsDark);

            StyleLanguageSelector(GetDlgItem(window, WizardLanguage), state.Theme.IsDark);
            RefreshWizardDpi(window, state);
            SetWizardText(window, WizardPath, state.Directory);
            SendDlgItemMessage(window, WizardPath, 0x00C5, 32767, 0);
            for (int index = 0; index < state.Languages.Length; index++)
                fixed (char* label = state.Languages[index].Label)
                    SendDlgItemMessage(window, WizardLanguage, 0x0143, 0, (nint)label); // CB_ADDSTRING
            int languageIndex = Array.FindIndex(state.Languages,
                choice => choice.Tag.Equals(state.SelectedLanguage, StringComparison.OrdinalIgnoreCase));
            if (languageIndex >= 0)
                SendDlgItemMessage(window, WizardLanguage, 0x014E, languageIndex, 0); // CB_SETCURSEL
            for (int index = 0; index < state.Options.Length; index++)
                SendDlgItemMessage(window, WizardOptionBase + index, 0x00F1, state.Selected[index] ? 1 : 0, 0);
            var anchors = new List<(int, Anchor)>
            {
                (ProductNameId, Anchor.Width), (CaptionId, Anchor.Width),
                (WizardTitle, Anchor.Width), (WizardBody, Anchor.Width),
                (WizardHint, Anchor.Width), (WizardDetail, Anchor.Width),
                (WizardFinishTitle, Anchor.Width), (WizardPath, Anchor.Width),
                (WizardBrowse, Anchor.Right), (WizardLanguageLabel, Anchor.Width), (WizardLanguage, Anchor.Width | Anchor.Dropdown),
                (WizardLaunch, Anchor.Width), (WizardFooter, Anchor.Bottom),
                (SkipId, Anchor.Right | Anchor.Bottom), (DeclineId, Anchor.Right | Anchor.Bottom)
            };
            for (int index = 0; index < state.Options.Length; index++)
                anchors.Add((WizardOptionBase + index, Anchor.Width));
            state.Layout = new DialogLayout(window, [.. anchors]);
            RenderWizardPage(window, state);
            return 0;
        }

        nint pointer = GetWindowLongPtr(window, slot);
        if (pointer == 0)
            return 0;
        var data = (WizardState)GCHandle.FromIntPtr(pointer).Target!;
        if (message == DpiChangedMessage)
        {
            PostMessage(window, RefreshDpiMessage, 0, 0);
            return 0;
        }
        if (message == RefreshDpiMessage)
        {
            RefreshWizardDpi(window, data);
            data.Layout?.Apply(window);
            PositionWizardPage(window, data);
            CenterPathText(window);
            InvalidateRect(window, 0, true);
            return 1;
        }
        if (message == MinimumSizeMessage && data.Layout is { } layout)
        {
            layout.SetMinimum(window, lParam);
            SetWindowLongPtr(window, 0, 0); // DWLP_MSGRESULT
            return 1;
        }
        if (message == ResizeMessage && wParam != 1 && data.Layout is { } resized)
        {
            resized.Apply(window);
            PositionWizardPage(window, data);
            CenterPathText(window);
            InvalidateRect(window, 0, true);
            return 0;
        }
        if (message == 0x0113 && wParam == UpgradeTimer && data.Page == 2 && data.Upgrade is { } upgrade)
        {
            UpdateUpgradePage(window, data, upgrade);
            return 1;
        }
        if (message == 0x002B && TryDrawAction(window, lParam, data, data.Theme))
            return 1;
        if (message == 0x0014)
            return 1;
        if (message == 0x000F)
        {
            BeginPaint(window, out PaintState paint);
            try { PaintWizardChrome(window, paint.Context, data); }
            finally { EndPaint(window, in paint); }
            return 0;
        }
        if (message is 0x0133 or 0x0134) // WM_CTLCOLOREDIT / WM_CTLCOLORLISTBOX
        {
            SetBkMode(wParam, 2);
            SetBkColor(wParam, data.Theme.Card);
            SetTextColor(wParam, data.Theme.Ink);
            return data.CardBrush;
        }
        if (message == 0x0135) // WM_CTLCOLORBTN
        {
            int id = GetDlgCtrlID(lParam);
            bool onCard = (id >= WizardOptionBase && id < WizardOptionBase + data.Options.Length) || id == WizardLaunch;
            SetBkMode(wParam, 2);
            SetBkColor(wParam, onCard ? data.Theme.Card : data.Theme.Backdrop);
            SetTextColor(wParam, data.Theme.Ink);
            return onCard ? data.CardBrush : data.BackdropBrush;
        }
        if (message == 0x0138) // WM_CTLCOLORSTATIC
        {
            int id = GetDlgCtrlID(lParam);
            if (id is ProductNameId or CaptionId)
            {
                SetBkMode(wParam, 1);
                SetTextColor(wParam, id == ProductNameId ? data.Theme.Ink : data.Theme.Secondary);
                return GetStockObject(5);
            }
            if (id >= WizardRail && id < WizardRail + 4)
            {
                int step = id - WizardRail;
                SetBkMode(wParam, 1);
                SetTextColor(wParam, step == data.Page ? data.Theme.Ink
                    : step < data.Page ? data.Theme.Secondary : data.Theme.Muted);
                return GetStockObject(5);
            }
            if (id == WizardFinishBody)
            {
                SetBkMode(wParam, 2);
                SetBkColor(wParam, data.Theme.Layer);
                SetTextColor(wParam, data.Theme.Secondary);
                return data.LayerBrush;
            }
            if (id == WizardDetail)
            {
                // This label updates in place when the target drive changes.
                SetBkMode(wParam, 2);
                SetBkColor(wParam, data.Theme.Layer);
                SetTextColor(wParam, data.Theme.Muted);
                return data.LayerBrush;
            }
            if (id == WizardHint)
            {
                SetBkMode(wParam, 2);
                SetBkColor(wParam, data.LocationConflict ? data.Theme.CautionSoft : data.Theme.InfoFill);
                SetTextColor(wParam, data.Theme.Ink);
                return data.LocationConflict ? data.CautionBrush : data.InfoBrush;
            }
            if (id == WizardLanguageLabel)
            {
                SetBkMode(wParam, 2);
                SetBkColor(wParam, data.Theme.Card);
                SetTextColor(wParam, data.Theme.Ink);
                return data.CardBrush;
            }
            SetBkMode(wParam, 1);
            SetTextColor(wParam, id switch
            {
                WizardTitle or WizardFinishTitle => data.Theme.Ink,
                WizardBody => data.Theme.Secondary,
                WizardFooter => data.Theme.Muted,
                _ => data.Theme.Ink
            });
            return GetStockObject(5); // NULL_BRUSH preserves the painted background.
        }
        if (message == 0x0010)
        {
            if (data.Page == 2 && data.Upgrade is { } running)
                running.Cancel();
            else
                EndDialog(window, data.Page == 3 ? AcceptId : DeclineId);
            return 1;
        }
        if (message != 0x0111)
            return 0;

        int commandId = (int)wParam & 0xffff;
        int notification = (int)((long)wParam >> 16) & 0xffff;
        if (notification == 1 && commandId == WizardLanguage) // CBN_SELCHANGE
        {
            nint selected = SendDlgItemMessage(window, WizardLanguage, 0x0147, 0, 0); // CB_GETCURSEL
            if (selected >= 0 && selected < data.Languages.Length)
            {
                string tag = data.Languages[(int)selected].Tag;
                if (!tag.Equals(data.SelectedLanguage, StringComparison.OrdinalIgnoreCase))
                {
                    data.Catalog = data.CreateCatalog?.Invoke(tag) ?? data.Catalog;
                    data.SelectedLanguage = tag;
                    RenderWizardPage(window, data, moveFocus: false);
                }
            }
            return 0;
        }
        if (commandId == WizardPath && notification is 0x0100 or 0x0200) // EN_SETFOCUS / EN_KILLFOCUS
        {
            var border = new WizardRect(114, 128, 362, 149);
            MapDialogRect(window, ref border);
            border.Right += data.Layout?.Extra(window).Width ?? 0;
            InvalidateWizardArea(window, in border, false);
            return 0;
        }
        if (notification == 0x0300 && commandId == WizardPath && data.Page == 1) // EN_CHANGE
        {
            ClearLocationConflict(window, data);
            UpdateLocationSummary(window, data, ReadWizardPath(window, data.Directory));
            return 0;
        }
        if (notification == 0 && commandId >= WizardOptionBase && commandId < WizardOptionBase + data.Options.Length)
        {
            int index = commandId - WizardOptionBase;
            data.Selected[index] = !data.Selected[index];
            InvalidateRect(GetDlgItem(window, commandId), 0, true);
            return 1;
        }

        try
        {
            switch ((int)wParam & 0xffff)
            {
                case DeclineId when data.Page == 2 && data.Upgrade is { } running:
                    running.Cancel();
                    return 1;
                case DeclineId:
                    EndDialog(window, DeclineId);
                    return 1;
                case BackId when data.Page is 1 or 2:
                    data.Page--;
                    RenderWizardPage(window, data);
                    return 1;
                case WizardBrowse:
                    string candidate = ReadWizardPath(window, data.Directory);
                    string? initial = Path.IsPathFullyQualified(candidate) ? Path.GetDirectoryName(candidate) : null;
                    var path = new char[32768];
                    fixed (char* output = path)
                    {
                        bool chosen = data.ClassicPicker ? FolderPicker.TrySelect(window, output, (uint)path.Length)
                            : FolderPicker.TrySelectModern(window, initial, output, (uint)path.Length);
                        if (chosen)
                        {
                            string selected = Path.Join(new string(output),
                                Path.GetFileName(Path.TrimEndingDirectorySeparator(data.Directory)));
                            SetWizardText(window, WizardPath, selected);
                            ClearLocationConflict(window, data);
                            UpdateLocationSummary(window, data, selected);
                        }
                    }
                    return 1;
                case AcceptId when data.Page == 3:
                    bool launch = !data.Preview && data.CanLaunch && data.LaunchSelected && data.Upgrade?.Failure is null;
                    EndDialog(window, launch ? SkipId : AcceptId);
                    return 1;
                case AcceptId when data.Page == 0 && data.Upgrade is { } pending:
                    if (SetTimer(window, UpgradeTimer, 80, 0) == 0)
                    {
                        EndDialog(window, DeclineId);
                        return 1;
                    }
                    pending.Start();
                    data.Page = 2;
                    RenderWizardPage(window, data);
                    return 1;
                case AcceptId when data.Upgrade is not null:
                    return 1;
                case WizardLaunch when notification == 0 && data.Page == 3 && data.CanLaunch:
                    data.LaunchSelected = !data.LaunchSelected;
                    InvalidateRect(GetDlgItem(window, WizardLaunch), 0, true);
                    return 1;
                case AcceptId:
                    if (data.Page == 1)
                    {
                        string selected = ReadWizardPath(window, data.Directory);
                        if (!Path.IsPathFullyQualified(selected))
                            throw new IOException(data.Catalog["requireAbsoluteDirectory"]);
                        data.Directory = data.Validate!(selected);
                        SetWizardText(window, WizardPath, data.Directory);
                        UpdateLocationSummary(window, data, data.Directory);
                    }
                    if (data.Page == 2 && !data.Preview)
                    {
                        EndDialog(window, AcceptId);
                        return 1;
                    }
                    data.Page++;
                    RenderWizardPage(window, data);
                    return 1;
                default:
                    return 0;
            }
        }
        catch (InstallDestinationException error) when (error.Failure == InstallDestinationFailure.MissingOwnershipReceipt && data.Page == 1)
        {
            data.LocationConflict = true;
            SetWizardText(window, WizardHint, data.Catalog["directoryMissingReceipt"]);
            InvalidateRect(window, 0, true);
            SetFocus(GetDlgItem(window, WizardPath));
            return 1;
        }
        catch (Exception error)
        {
            try { Notify(data.Title, data.Catalog["failed"], error.Message, data.Catalog["closeButton"], owner: window); }
            catch (IOException) { InstallerDialogs.Show(data.Title, error.Message, failed: true); }
            return 1;
        }
    }

    private static void RenderWizardPage(nint window, WizardState state, bool moveFocus = true)
    {
        var catalog = state.Catalog;
        string[] labels = [catalog["wizardWelcome"], catalog["wizardLocationLabel"], catalog["wizardOptions"], catalog["wizardFinish"]];
        bool isUpgrade = state.Upgrade is not null;
        if (isUpgrade)
            labels[2] = catalog["upgrade"];
        for (int index = 0; index < labels.Length; index++)
        {
            SetWizardText(window, WizardRail + index, labels[index]);
            nint railFont = index == state.Page ? state.RailActiveFont : state.RailFont;
            if (railFont != 0)
                SendDlgItemMessage(window, WizardRail + index, 0x0030, railFont, 1);
        }
        SetWizardText(window, SkipId, catalog["wizardBack"]);
        SetWizardText(window, DeclineId, catalog["cancelButton"]);
        SetWizardText(window, WizardBrowse, catalog["wizardBrowse"]);
        SetWizardText(window, WizardLaunch, catalog["launchInstalled"]);
        SetWizardText(window, WizardLanguageLabel, catalog["wizardLanguage"]);
        for (int index = 0; index < state.Options.Length; index++)
            SetWizardText(window, WizardOptionBase + index, state.Options[index].For(state.SelectedLanguage));
        SetWindowText(window, state.Preview
            ? $"{catalog["previewTitle"]} — {state.Title} {catalog["setupTitleSuffix"]}"
            : $"{state.Title} {catalog["setupTitleSuffix"]}");
        SetWizardText(window, CaptionId,
            $"{catalog["wizardVersion"]} {state.Product.Version}  ·  {catalog["publisher"]}: {state.Product.Publisher}");
        int selectedLanguage = Array.FindIndex(state.Languages,
            choice => choice.Tag.Equals(state.SelectedLanguage, StringComparison.OrdinalIgnoreCase));
        if (selectedLanguage >= 0)
            SendDlgItemMessage(window, WizardLanguage, 0x014E, selectedLanguage, 0); // CB_SETCURSEL
        SetWizardText(window, WizardTitle, state.Page switch
        {
            0 => isUpgrade ? $"{catalog["upgrade"]} {state.Product.Name}"
                : catalog.Format("wizardWelcomeTitle", state.Product.Name),
            1 => catalog["wizardLocationTitle"],
            _ => labels[state.Page]
        });
        SetWizardText(window, WizardBody, state.Page switch
        {
            0 => isUpgrade ? $"{catalog["installedVersion"]}: {state.Upgrade!.InstalledVersion}  →  {state.Product.Version}"
                : catalog["wizardWelcomeBody"],
            1 => catalog.Format("wizardLocationBody", state.Product.Name),
            2 => isUpgrade ? catalog["operationInProgress"]
                : state.Options.Length == 0 ? catalog["wizardNoOptions"] : catalog["wizardOptionsBody"],
            _ => ""
        });
        SetWizardText(window, WizardFinishTitle, state.Upgrade?.Failure is not null ? catalog["failed"]
            : state.Preview ? catalog["previewTitle"] : catalog.Format("wizardFinishedTitle", state.Product.Name));
        SetWizardText(window, WizardFinishBody,
            (state.Upgrade?.Failure ?? catalog[state.Preview ? "previewComplete" : "complete"]).ReplaceLineEndings("\r\n"));
        ToggleWizardControl(window, WizardTitle, state.Page != 3);
        ToggleWizardControl(window, WizardBody, state.Page != 3);
        ToggleWizardControl(window, WizardFinishTitle, state.Page == 3);
        ToggleWizardControl(window, WizardFinishBody, state.Page == 3);
        if (state.Page == 3)
            ShowScrollBar(GetDlgItem(window, WizardFinishBody), 1, state.Upgrade?.Failure is not null);
        SetWizardText(window, WizardHint, state.Page == 1
            ? catalog[state.LocationConflict ? "directoryMissingReceipt" : "wizardUserScopeHint"] : "");
        if (state.Page == 1)
            UpdateLocationSummary(window, state, state.Directory);
        else
            SetWizardText(window, WizardDetail, "");
        SetWizardText(window, WizardFooter, state.Preview
            ? $"RelaxPack  ·  {catalog["previewTitle"]}"
            : $"RelaxPack  ·  {catalog["currentUser"]}");
        SetWizardText(window, AcceptId, state.Page switch
        {
            0 when isUpgrade => catalog["upgrade"],
            2 => catalog[state.Preview ? "wizardNext" : "install"],
            3 => catalog["wizardFinish"],
            _ => catalog["wizardNext"]
        });
        ToggleWizardControl(window, WizardPath, state.Page == 1);
        ToggleWizardControl(window, WizardBrowse, state.Page == 1);
        ToggleWizardControl(window, WizardDetail, state.Page == 1 || isUpgrade && state.Page == 2);
        ToggleWizardControl(window, WizardHint, state.Page == 1);
        ToggleWizardControl(window, WizardLanguageLabel, state.Page == 0 && !isUpgrade);
        ToggleWizardControl(window, WizardLanguage, state.Page == 0 && !isUpgrade);
        ToggleWizardControl(window, WizardLaunch, state.Page == 3 && state.CanLaunch && state.Upgrade?.Failure is null);
        ToggleWizardControl(window, DeclineId, state.Page != 3);
        ToggleWizardControl(window, SkipId, !isUpgrade && state.Page is 1 or 2);
        ToggleWizardControl(window, AcceptId, !isUpgrade || state.Page != 2);
        for (int index = 0; index < state.Options.Length; index++)
            ToggleWizardControl(window, WizardOptionBase + index, state.Page == 2);
        PositionWizardPage(window, state);
        SendMessage(window, 0x0401, AcceptId, 0);
        if (moveFocus)
        {
            SetFocus(GetDlgItem(window, state.Page == 1 ? WizardPath : isUpgrade && state.Page == 2 ? DeclineId : AcceptId));
            if (state.Page == 1)
                SendDlgItemMessage(window, WizardPath, 0x00B1, 0, 0); // EM_SETSEL
        }
        InvalidateRect(window, 0, true);
    }

    private static void RefreshWizardDpi(nint window, WizardState state)
    {
        uint dpi = GetDpiForWindow(window);
        string face = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "zh" => "Microsoft YaHei UI",
            "ja" => "Yu Gothic UI",
            _ => "Segoe UI"
        };
        state.HeadingFont = ReplaceFont(state.HeadingFont, 16, 600, dpi, face);
        state.ProductFont = ReplaceFont(state.ProductFont, 13, 600, dpi, face);
        state.FinishFont = ReplaceFont(state.FinishFont, 15, 600, dpi, face);
        state.BodyFont = ReplaceFont(state.BodyFont, 10, 400, dpi, face);
        state.SmallFont = ReplaceFont(state.SmallFont, 9, 400, dpi, face);
        state.RailFont = ReplaceFont(state.RailFont, 9, 400, dpi, face);
        state.RailActiveFont = ReplaceFont(state.RailActiveFont, 9, 600, dpi, face);
        state.ButtonFont = ReplaceFont(state.ButtonFont, 9, 400, dpi, face);
        state.PathFont = ReplaceFont(state.PathFont, 10, 400, dpi, face);
        if (state.HeadingFont != 0)
            SendDlgItemMessage(window, WizardTitle, 0x0030, state.HeadingFont, 1);
        if (state.FinishFont != 0)
            SendDlgItemMessage(window, WizardFinishTitle, 0x0030, state.FinishFont, 1);
        if (state.ProductFont != 0)
            SendDlgItemMessage(window, ProductNameId, 0x0030, state.ProductFont, 1);
        foreach (int id in new[] { WizardBody, WizardFinishBody, WizardHint, WizardDetail, WizardLaunch,
                     WizardLanguage })
            if (state.BodyFont != 0)
                SendDlgItemMessage(window, id, 0x0030, state.BodyFont, 1);
        if (state.RailActiveFont != 0)
            SendDlgItemMessage(window, WizardLanguageLabel, 0x0030, state.RailActiveFont, 1);
        // CB_SETITEMHEIGHT: selection field and popup rows, in device pixels.
        SendDlgItemMessage(window, WizardLanguage, 0x0153, -1, (nint)(26 * dpi / 96));
        SendDlgItemMessage(window, WizardLanguage, 0x0153, 0, (nint)(28 * dpi / 96));
        if (state.SmallFont != 0)
            SendDlgItemMessage(window, CaptionId, 0x0030, state.SmallFont, 1);
        if (state.SmallFont != 0)
            SendDlgItemMessage(window, WizardFooter, 0x0030, state.SmallFont, 1);
        if (state.PathFont != 0)
            SendDlgItemMessage(window, WizardPath, 0x0030, state.PathFont, 1);
        foreach (int id in new[] { AcceptId, DeclineId, SkipId, WizardBrowse })
            if (state.ButtonFont != 0)
                SendDlgItemMessage(window, id, 0x0030, state.ButtonFont, 1);
        for (int index = 0; index < 4; index++)
            if (state.RailFont != 0)
                SendDlgItemMessage(window, WizardRail + index, 0x0030,
                    index == state.Page ? state.RailActiveFont : state.RailFont, 1);
        nint textMargin = (nint)Math.Max(4, (int)dpi * 6 / 96);
        SendDlgItemMessage(window, WizardPath, 0x00D3, 3, textMargin | (textMargin << 16)); // EM_SETMARGINS
        CenterPathText(window);
        state.Icon = RefreshCaptionIcon(window, dpi, state.Icon);
    }

    private static void PositionWizardPage(nint window, WizardState state)
    {
        var (extraWidth, extraHeight) = state.Layout?.Extra(window) ?? (0, 0);
        int acceptLeft = state.Page == 3 ? FooterRightLeft : FooterNextLeft;
        var primary = new WizardRect(acceptLeft, FooterButtonTop, acceptLeft + FooterButtonWidth, FooterButtonTop + WizardButtonHeight);
        MapDialogRect(window, ref primary);
        SetWindowPos(GetDlgItem(window, AcceptId), 0, primary.Left + extraWidth, primary.Top + extraHeight,
            primary.Right - primary.Left, primary.Bottom - primary.Top, 0x0014);
        var message = new WizardRect(160, 96, 422, state.Upgrade?.Failure is not null ? 246 : 148);
        MapDialogRect(window, ref message);
        int bodyHeight = message.Bottom - message.Top + (state.Upgrade?.Failure is not null ? extraHeight : 0);
        SetWindowPos(GetDlgItem(window, WizardFinishBody), 0, message.Left, message.Top,
            message.Right - message.Left + extraWidth, bodyHeight, 0x0014);
    }

    private static string ReadWizardPath(nint window, string fallback)
    {
        var buffer = new char[32768];
        fixed (char* output = buffer)
        {
            nint length = SendDlgItemMessage(window, WizardPath, 0x000E, 0, 0); // WM_GETTEXTLENGTH
            nint copied = SendDlgItemMessage(window, WizardPath, 0x000D, buffer.Length, (nint)output);
            if (copied != length || copied < 0 || copied >= buffer.Length)
                return fallback;
            return new string(output, 0, (int)copied).ReplaceLineEndings("").Trim();
        }
    }

    private static void ClearLocationConflict(nint window, WizardState state)
    {
        if (!state.LocationConflict)
            return;
        state.LocationConflict = false;
        SetWizardText(window, WizardHint, state.Catalog["wizardUserScopeHint"]);
        InvalidateRect(window, 0, true);
    }

    private static void UpdateLocationSummary(nint window, WizardState state, string directory)
    {
        string required = $"{state.Bytes / 1048576d:N1} MiB";
        string available = DescribeAvailableSpace(directory);
        SetWizardText(window, WizardDetail,
            $"{state.Catalog["wizardRequiredSpace"]}: {required}    {state.Catalog["wizardAvailableSpace"]}: {available}");
    }

    private static string DescribeAvailableSpace(string directory)
    {
        try
        {
            if (!Path.IsPathFullyQualified(directory))
                return "—";
            string? root = Path.GetPathRoot(Path.GetFullPath(directory));
            if (string.IsNullOrEmpty(root))
                return "—";
            var drive = new DriveInfo(root);
            if (!drive.IsReady)
                return "—";
            long available = drive.AvailableFreeSpace;
            double gibibytes = available / 1073741824d;
            return gibibytes >= 1 ? $"{gibibytes:N1} GiB" : $"{available / 1048576d:N0} MiB";
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
            or NotSupportedException or System.Security.SecurityException)
        {
            return "—";
        }
    }

    private static void CenterPathText(nint window)
    {
        nint path = GetDlgItem(window, WizardPath);
        if (path == 0)
            return;
        GetClientRect(path, out WizardRect client);
        int textHeight = Math.Max(14, (int)GetDpiForWindow(window) * 18 / 96);
        nint device = GetDC(path);
        if (device != 0)
        {
            nint font = SendMessage(path, 0x0031, 0, 0); // WM_GETFONT
            nint previous = font != 0 ? SelectObject(device, font) : 0;
            if (GetTextMetrics(device, out TextMetric metrics) && metrics.Height > 0)
                textHeight = metrics.Height;
            if (previous != 0)
                SelectObject(device, previous);
            ReleaseDC(path, device);
        }
        int top = Math.Max(0, (client.Bottom - client.Top - textHeight) / 2);
        var rectangle = new WizardRect(3, top, client.Right - 3, Math.Min(client.Bottom, top + textHeight + 2));
        SendMessage(path, 0x00B3, 0, (nint)(&rectangle)); // EM_SETRECT
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextMetric
    {
        public int Height, Ascent, Descent, InternalLeading, ExternalLeading;
        public int AverageCharWidth, MaxCharWidth, Weight, Overhang, DigitizedAspectX, DigitizedAspectY;
        public ushort FirstChar, LastChar, DefaultChar, BreakChar;
        public byte Italic, Underlined, StruckOut, PitchAndFamily, CharSet;
    }

    private static void SetWizardText(nint window, int id, string value)
    {
        fixed (char* text = value)
            SendDlgItemMessage(window, id, 0x000C, 0, (nint)text);
    }

    private static void SetWindowText(nint window, string value)
    {
        fixed (char* text = value)
            SendMessage(window, 0x000C, 0, (nint)text);
    }

    private static void ToggleWizardControl(nint window, int id, bool visible) =>
        ShowWindow(GetDlgItem(window, id), visible ? 5 : 0);

    [StructLayout(LayoutKind.Sequential)]
    private record struct WizardRect(int Left, int Top, int Right, int Bottom);

    [LibraryImport("user32.dll")]
    private static partial nint GetDlgItem(nint window, int id);

    [LibraryImport("user32.dll")]
    private static partial int GetDlgCtrlID(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowScrollBar(nint window, int bar, [MarshalAs(UnmanagedType.Bool)] bool show);

    [LibraryImport("user32.dll")]
    private static partial int EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enabled);

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint window);

    [LibraryImport("user32.dll", EntryPoint = "InvalidateRect")]
    private static partial int InvalidateWizardArea(nint window, in WizardRect rectangle, [MarshalAs(UnmanagedType.Bool)] bool erase);

    [LibraryImport("user32.dll")]
    private static partial int InvalidateRect(nint window, nint rectangle, [MarshalAs(UnmanagedType.Bool)] bool erase);

    [LibraryImport("user32.dll")]
    private static partial int MapDialogRect(nint window, ref WizardRect rectangle);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int FillRect(nint context, in WizardRect rectangle, nint brush);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out WizardRect rectangle);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll", EntryPoint = "GetTextMetricsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTextMetrics(nint context, out TextMetric metrics);
}
