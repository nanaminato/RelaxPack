using System.Runtime.InteropServices;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class TextDialog
{
    private const uint ResizableDialog = 0x00050000; // WS_THICKFRAME | WS_MAXIMIZEBOX
    private const uint WrappedMessage = 0x00200844; // WS_VSCROLL | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL
    private const uint ResizeMessage = 0x0005, MinimumSizeMessage = 0x0024;

    [Flags]
    private enum Anchor { Right = 1, Bottom = 2, Width = 4, Height = 8, Dropdown = 16 }

    private sealed class DialogLayout(nint window, params (int Id, Anchor Anchor)[] rules)
    {
        private readonly int initialDpi = (int)GetDpiForWindow(window);
        private readonly WizardRect initialClient = ClientBounds(window);
        private readonly WizardRect initialFrame = WindowBounds(window);
        private readonly (nint Handle, WizardRect Bounds, Anchor Anchor)[] controls = Capture(window, rules);

        public (int Width, int Height) Extra(nint window)
        {
            var client = ClientBounds(window);
            int dpi = (int)GetDpiForWindow(window);
            return (Math.Max(0, client.Right - Scale(initialClient.Right, dpi)),
                Math.Max(0, client.Bottom - Scale(initialClient.Bottom, dpi)));
        }

        public void Apply(nint window)
        {
            var (width, height) = Extra(window);
            int dpi = (int)GetDpiForWindow(window);
            foreach (var (handle, bounds, anchor) in controls)
            {
                int x = Scale(bounds.Left, dpi) + ((anchor & Anchor.Right) != 0 ? width : 0);
                int y = Scale(bounds.Top, dpi) + ((anchor & Anchor.Bottom) != 0 ? height : 0);
                int w = Scale(bounds.Right - bounds.Left, dpi) + ((anchor & Anchor.Width) != 0 ? width : 0);
                int h = Scale(bounds.Bottom - bounds.Top, dpi) + ((anchor & Anchor.Height) != 0 ? height : 0);
                SetWindowPos(handle, 0, x, y, w, h, 0x0014); // SWP_NOACTIVATE | SWP_NOZORDER
            }
        }

        private int Scale(int pixels, int dpi) => (int)Math.Round((double)pixels * dpi / initialDpi);

        public void SetMinimum(nint window, nint address)
        {
            var limits = (WindowSizeLimits*)address;
            int dpi = (int)GetDpiForWindow(window);
            limits->MinTrack = new(Scale(initialFrame.Right - initialFrame.Left, dpi),
                Scale(initialFrame.Bottom - initialFrame.Top, dpi));
        }

        private static (nint, WizardRect, Anchor)[] Capture(nint window, (int Id, Anchor Anchor)[] rules)
        {
            var result = new List<(nint, WizardRect, Anchor)>(rules.Length);
            foreach (var (id, anchor) in rules)
            {
                nint handle = GetDlgItem(window, id);
                if (handle == 0)
                    continue;
                var bounds = WindowBounds(handle);
                MapWindowPoints(0, window, ref bounds, 2);
                // A combo box reports the closed height; SWP_NOSIZE would also prevent
                // widening it. Preserve the drop-down's full height when resizing.
                if ((anchor & Anchor.Dropdown) != 0 &&
                    SendMessage(handle, 0x0152, 0, (nint)(&bounds)) != 0) // CB_GETDROPPEDCONTROLRECT
                    MapWindowPoints(0, window, ref bounds, 2);
                result.Add((handle, bounds, anchor));
            }
            return result.ToArray();
        }

        private static WizardRect WindowBounds(nint window)
        {
            GetWindowRect(window, out var rectangle);
            return rectangle;
        }

        private static WizardRect ClientBounds(nint window)
        {
            GetClientRect(window, out var rectangle);
            return rectangle;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct WindowPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowSizeLimits
    {
        public WindowPoint Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out WizardRect rectangle);

    [LibraryImport("user32.dll")]
    private static partial int MapWindowPoints(nint from, nint to, ref WizardRect rectangle, uint points);
}
