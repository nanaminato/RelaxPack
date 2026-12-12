using System.Runtime.InteropServices;

namespace RelaxPack.Windows;

internal static unsafe class RestartManager
{
    private const int ErrorMoreData = 234;
    private const int RmSessionKeyLength = 32;
    private const int CchRmMaxAppName = 255;
    private const int CchRmMaxSvcName = 63;

    public static string[] GetLockingProcesses(string fullPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(fullPath))
            return [];

        if (!NativeLibrary.TryLoad("rstrtmgr.dll", out nint library))
            return [];

        uint sessionHandle = 0;
        delegate* unmanaged[Stdcall]<uint, int> rmEndSession = null;
        try
        {
            if (!NativeLibrary.TryGetExport(library, "RmStartSession", out nint startPtr)
                || !NativeLibrary.TryGetExport(library, "RmRegisterResources", out nint registerPtr)
                || !NativeLibrary.TryGetExport(library, "RmGetList", out nint getListPtr)
                || !NativeLibrary.TryGetExport(library, "RmEndSession", out nint endPtr))
                return [];

            var rmStartSession = (delegate* unmanaged[Stdcall]<uint*, int, char*, int>)startPtr;
            var rmRegisterResources = (delegate* unmanaged[Stdcall]<uint, uint, char**, uint, RM_UNIQUE_PROCESS*, uint, char**, int>)registerPtr;
            var rmGetList = (delegate* unmanaged[Stdcall]<uint, uint*, uint*, RM_PROCESS_INFO*, uint*, int>)getListPtr;
            rmEndSession = (delegate* unmanaged[Stdcall]<uint, int>)endPtr;

            char* sessionKey = stackalloc char[RmSessionKeyLength + 1];
            sessionKey[0] = '\0';
            if (rmStartSession(&sessionHandle, 0, sessionKey) != 0)
                return [];

            fixed (char* pathPtr = fullPath)
            {
                char* resources = pathPtr;
                if (rmRegisterResources(sessionHandle, 1, &resources, 0, null, 0, null) != 0)
                    return [];
            }

            uint needed = 0;
            uint count = 0;
            uint rebootReasons = 0;
            int result = rmGetList(sessionHandle, &needed, &count, null, &rebootReasons);
            if (result != ErrorMoreData || needed == 0)
                return [];

            count = Math.Min(needed + 4, 64);
            var infos = new RM_PROCESS_INFO[count];
            fixed (RM_PROCESS_INFO* infoPtr = infos)
            {
                result = rmGetList(sessionHandle, &needed, &count, infoPtr, &rebootReasons);
                if (result != 0 || count == 0)
                    return [];
            }

            var processes = new List<string>((int)count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                int pid = infos[i].Process.dwProcessId;
                string name;
                fixed (char* appName = infos[i].strAppName)
                    name = new string(appName).Trim();
                string label = string.IsNullOrEmpty(name) ? $"PID {pid}" : $"{name} (PID {pid})";
                if (seen.Add(label))
                    processes.Add(label);
            }
            return processes.ToArray();
        }
        catch
        {
            return [];
        }
        finally
        {
            if (sessionHandle != 0 && rmEndSession is not null)
                _ = rmEndSession(sessionHandle);
            NativeLibrary.Free(library);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        public fixed char strAppName[CchRmMaxAppName + 1];
        public fixed char strServiceShortName[CchRmMaxSvcName + 1];
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        public int bRestartable;
    }
}
