using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RelaxPack.Bootstrapper;

internal static unsafe partial class FolderPicker
{
    public static bool TrySelectModern(nint owner, string? initialDirectory, char* output, uint capacity)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        const uint apartmentThreaded = 2;
        const int changedApartment = unchecked((int)0x80010106);
        int initialized = CoInitializeEx(0, apartmentThreaded);
        string? selected;
        bool available;
        if (initialized >= 0)
        {
            try { (available, selected) = ShowModern(owner, initialDirectory); }
            finally { CoUninitialize(); }
        }
        else if (initialized == changedApartment)
        {
            (available, selected) = RunInSta(owner, initialDirectory);
        }
        else
            return TrySelect(owner, output, capacity);

        if (!available)
            return TrySelect(owner, output, capacity);
        if (selected is null || (uint)selected.Length >= capacity)
            return false;
        selected.AsSpan().CopyTo(new Span<char>(output, (int)capacity));
        output[selected.Length] = '\0';
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static (bool Available, string? Selected) RunInSta(nint owner, string? initialDirectory)
    {
        (bool Available, string? Selected) result = (false, null);
        var worker = new Thread(() =>
        {
            if (CoInitializeEx(0, 2) < 0)
                return;
            try { result = ShowModern(owner, initialDirectory); }
            finally { CoUninitialize(); }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        // Dispatch the owner's sent messages during the modal shell dialog.
        // Omitting QS_POSTMESSAGE leaves installer actions queued until it closes.
        while (!worker.Join(15))
            PeekMessage(out _, 0, 0, 0, 0x00400000); // PM_QS_SENDMESSAGE
        return result;
    }

    private static (bool Available, string? Selected) ShowModern(nint owner, string? initialDirectory)
    {
        var classId = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
        var interfaceId = new Guid("D57C7288-D4AD-4768-BE02-9D969532D960");
        if (CoCreateInstance(in classId, 0, 1, in interfaceId, out nint dialog) < 0)
            return (false, null);

        var methods = *(FileOpenDialogMethods**)dialog;
        try
        {
            const uint pickFolders = 0x20, forceFileSystem = 0x40, pathMustExist = 0x800, dontAddToRecent = 0x02000000;
            if (methods->GetOptions(dialog, out uint options) < 0 ||
                methods->SetOptions(dialog, options | pickFolders | forceFileSystem | pathMustExist | dontAddToRecent) < 0)
                return (false, null);

            var shellItemId = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            if (!string.IsNullOrEmpty(initialDirectory) &&
                SHCreateItemFromParsingName(initialDirectory, 0, in shellItemId, out nint initial) >= 0)
            {
                try { methods->SetFolder(dialog, initial); }
                finally { (*(ShellItemMethods**)initial)->Release(initial); }
            }

            const int cancelled = unchecked((int)0x800704C7);
            int result = methods->Show(dialog, owner);
            if (result == cancelled)
                return (true, null);
            if (result < 0 || methods->GetResult(dialog, out nint item) < 0)
                return (false, null);
            try
            {
                const uint fileSystemPath = 0x80058000;
                if ((*(ShellItemMethods**)item)->GetDisplayName(item, fileSystemPath, out nint path) < 0)
                    return (true, null);
                try { return (true, Marshal.PtrToStringUni(path)); }
                finally { Marshal.FreeCoTaskMem(path); }
            }
            finally { (*(ShellItemMethods**)item)->Release(item); }
        }
        finally { methods->Release(dialog); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileOpenDialogMethods
    {
        public nint QueryInterface, AddRef;
        public delegate* unmanaged[Stdcall]<nint, uint> Release;
        public delegate* unmanaged[Stdcall]<nint, nint, int> Show;
        public nint SetFileTypes, SetFileTypeIndex, GetFileTypeIndex, Advise, Unadvise;
        public delegate* unmanaged[Stdcall]<nint, uint, int> SetOptions;
        public delegate* unmanaged[Stdcall]<nint, out uint, int> GetOptions;
        public nint SetDefaultFolder;
        public delegate* unmanaged[Stdcall]<nint, nint, int> SetFolder;
        public nint GetFolder, GetCurrentSelection, SetFileName, GetFileName, SetTitle, SetOkButtonLabel, SetFileNameLabel;
        public delegate* unmanaged[Stdcall]<nint, out nint, int> GetResult;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellItemMethods
    {
        public nint QueryInterface, AddRef;
        public delegate* unmanaged[Stdcall]<nint, uint> Release;
        public nint BindToHandler, GetParent;
        public delegate* unmanaged[Stdcall]<nint, uint, out nint, int> GetDisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Window;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint binding, in Guid iid, out nint item);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out NativeMessage message, nint window, uint minimum, uint maximum, uint flags);
}
