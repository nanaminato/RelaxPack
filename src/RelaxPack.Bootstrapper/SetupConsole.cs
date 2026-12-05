using System.Runtime.InteropServices;
using System.Text;

namespace RelaxPack.Bootstrapper;

internal static partial class SetupConsole
{
    public static bool Initialize(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            return true;

        // A GUI-subsystem executable never creates a console. Command-line
        // invocations can still use their parent's console or redirected handles.
        const int standardInput = -10;
        const uint fileTypeDisk = 1, fileTypePipe = 3;
        bool redirectedInput = GetFileType(GetStdHandle(standardInput)) is fileTypeDisk or fileTypePipe;
        bool graphical = args.Contains("--gui") || args.Contains("--preview");
        if (!graphical && (args.Length != 0 || redirectedInput))
            AttachConsole(uint.MaxValue);
        // A GUI process may have no console code page even when its parent
        // supplied pipes. Keep localized diagnostics intact in automation.
        if (Console.IsOutputRedirected)
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        if (Console.IsErrorRedirected)
            Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        return redirectedInput;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint processId);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int standardHandle);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetFileType(nint handle);
}
