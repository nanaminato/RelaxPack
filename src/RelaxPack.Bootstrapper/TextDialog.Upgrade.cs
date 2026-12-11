using System.Runtime.InteropServices;
using RelaxPack.Core;
using RelaxPack.Localization;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private const uint UpgradeTimer = 1;

    internal sealed class WizardUpgrade(string installedVersion, CancellationTokenSource cancellation,
        Action<WizardUpgrade> apply, Func<Exception, string> describeError)
    {
        private readonly object gate = new();
        private bool committing;
        private int percentage = -1;
        public string InstalledVersion { get; } = installedVersion;
        public Task? Work { get; private set; }
        public string? Failure { get; private set; }
        public int Percentage => Volatile.Read(ref percentage);

        public bool CanCancel
        {
            get { lock (gate) return !committing && !cancellation.IsCancellationRequested; }
        }

        public void Start() => Work = Task.Run(() => apply(this));

        public void ReportBytes(long copied, long total, string path) =>
            Volatile.Write(ref percentage, total > 0 ? Math.Clamp((int)(100d * copied / total), 0, 100) : 0);

        public void BeginCommit()
        {
            lock (gate)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                committing = true;
            }
        }

        public void Cancel()
        {
            lock (gate)
            {
                if (!committing)
                    cancellation.Cancel();
            }
        }

        public void Finish(Catalog catalog)
        {
            if (Work!.IsCanceled)
                Failure = catalog["cancel"];
            else if (Work.Exception?.InnerException is { } error)
                Failure = error is OperationCanceledException ? catalog["cancel"] : describeError(error);
        }
    }

    internal static bool RunUpgradeWizard(string title, Product product, Catalog catalog, string directory,
        bool canLaunch, WizardUpgrade upgrade)
    {
        var state = new WizardState(title, product, catalog, directory, [], 0, false, false, canLaunch, null)
        {
            Upgrade = upgrade
        };
        nint result = ShowWizard(state);
        if (upgrade.Work is null)
            throw new OperationCanceledException();
        upgrade.Work.GetAwaiter().GetResult();
        return result == SkipId;
    }

    private static void UpdateUpgradePage(nint window, WizardState state, WizardUpgrade upgrade)
    {
        if (upgrade.Work!.IsCompleted)
        {
            KillTimer(window, UpgradeTimer);
            upgrade.Finish(state.Catalog);
            state.Page = 3;
            RenderWizardPage(window, state);
            return;
        }

        EnableWindow(GetDlgItem(window, DeclineId), upgrade.CanCancel);
        int percent = upgrade.Percentage;
        if (percent == state.DisplayedUpgradePercentage)
            return;
        state.DisplayedUpgradePercentage = percent;
        SetWizardText(window, WizardDetail, percent < 0 ? "" : $"{percent}%");
        var track = UpgradeTrack;
        Map(window, ref track);
        track.Right += state.Layout?.Extra(window).Width ?? 0;
        InvalidateWizardArea(window, in track, false);
    }

    [LibraryImport("user32.dll")]
    private static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);

    [LibraryImport("user32.dll")]
    private static partial int KillTimer(nint window, nuint id);
}
