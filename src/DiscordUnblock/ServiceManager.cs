using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DiscordUnblock;

/// <summary>
/// Службы Windows через WinAPI напрямую: binPath передаётся как есть,
/// без капризного экранирования кавычек в sc.exe.
/// </summary>
public static class ServiceManager
{
    public const uint Stopped = 1, StartPending = 2, StopPending = 3, Running = 4;

    private const uint SC_MANAGER_ALL_ACCESS = 0xF003F;
    private const uint SERVICE_ALL_ACCESS = 0xF01FF;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_WIN32_OWN_PROCESS = 0x10;
    private const uint SERVICE_AUTO_START = 2;
    private const uint SERVICE_DEMAND_START = 3;
    private const uint SERVICE_ERROR_NORMAL = 1;
    private const uint SERVICE_CONTROL_STOP = 1;
    private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;
    private const int ERROR_SERVICE_NOT_ACTIVE = 1062;
    private const int ERROR_SERVICE_MARKED_FOR_DELETE = 1072;
    private const int ERROR_SERVICE_EXISTS = 1073;
    private const int ERROR_SERVICE_ALREADY_RUNNING = 1056;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode,
            dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_DESCRIPTION { public string lpDescription; }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManagerW(string? machine, string? db, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateServiceW(IntPtr scm, string name, string display, uint access, uint type,
        uint start, uint errorControl, string binPath, string? group, IntPtr tag, string? deps, string? user, string? pwd);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenServiceW(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool StartServiceW(IntPtr svc, int argc, IntPtr argv);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr svc, uint control, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr svc, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DeleteService(IntPtr svc);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool ChangeServiceConfig2W(IntPtr svc, uint level, ref SERVICE_DESCRIPTION info);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr h);

    private static IntPtr OpenScm()
    {
        var scm = OpenSCManagerW(null, null, SC_MANAGER_ALL_ACCESS);
        if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenSCManager");
        return scm;
    }

    /// <summary>Состояние службы или null, если её нет.</summary>
    public static uint? QueryState(string name)
    {
        var scm = OpenSCManagerW(null, null, 0x0001 /*CONNECT*/);
        if (scm == IntPtr.Zero) return null;
        try
        {
            var svc = OpenServiceW(scm, name, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return null;
            try
            {
                var st = new SERVICE_STATUS();
                return QueryServiceStatus(svc, ref st) ? st.dwCurrentState : null;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static bool Exists(string name) => QueryState(name) is not null;

    public static bool WaitState(string name, uint state, int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (QueryState(name) == state) return true;
            Thread.Sleep(200);
        }
        return QueryState(name) == state;
    }

    public static void Stop(string name, int timeoutMs = 10000)
    {
        var scm = OpenScm();
        try
        {
            var svc = OpenServiceW(scm, name, SERVICE_ALL_ACCESS);
            if (svc == IntPtr.Zero) return;
            try
            {
                var st = new SERVICE_STATUS();
                if (!ControlService(svc, SERVICE_CONTROL_STOP, ref st))
                {
                    var err = Marshal.GetLastWin32Error();
                    if (err != ERROR_SERVICE_NOT_ACTIVE) Log.Write($"Остановка службы {name}: код {err}");
                }
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
        WaitState(name, Stopped, timeoutMs);
    }

    /// <summary>Остановить и удалить службу; дождаться, пока она реально исчезнет.</summary>
    public static void Remove(string name)
    {
        if (!Exists(name)) return;
        Stop(name);
        var scm = OpenScm();
        try
        {
            var svc = OpenServiceW(scm, name, SERVICE_ALL_ACCESS);
            if (svc != IntPtr.Zero)
            {
                if (!DeleteService(svc))
                {
                    var err = Marshal.GetLastWin32Error();
                    if (err != ERROR_SERVICE_MARKED_FOR_DELETE) throw new Win32Exception(err, $"DeleteService {name}");
                }
                CloseServiceHandle(svc);
            }
        }
        finally { CloseServiceHandle(scm); }

        var until = Environment.TickCount64 + 10000;
        while (Exists(name) && Environment.TickCount64 < until) Thread.Sleep(200);
    }

    public static void Create(string name, string display, string description, string binPath, bool autoStart)
    {
        var scm = OpenScm();
        try
        {
            IntPtr svc = IntPtr.Zero;
            for (var attempt = 0; attempt < 20; attempt++)
            {
                svc = CreateServiceW(scm, name, display, SERVICE_ALL_ACCESS, SERVICE_WIN32_OWN_PROCESS,
                    autoStart ? SERVICE_AUTO_START : SERVICE_DEMAND_START, SERVICE_ERROR_NORMAL,
                    binPath, null, IntPtr.Zero, null, null, null);
                if (svc != IntPtr.Zero) break;
                var err = Marshal.GetLastWin32Error();
                // Служба ещё «помечена на удаление» — подождать
                if (err is ERROR_SERVICE_MARKED_FOR_DELETE or ERROR_SERVICE_EXISTS) { Thread.Sleep(500); continue; }
                throw new Win32Exception(err, $"CreateService {name}");
            }
            if (svc == IntPtr.Zero)
                throw new Exception($"Служба {name} всё ещё удаляется. Закройте «Службы» (services.msc) и повторите.");

            var desc = new SERVICE_DESCRIPTION { lpDescription = description };
            ChangeServiceConfig2W(svc, 1 /*SERVICE_CONFIG_DESCRIPTION*/, ref desc);
            CloseServiceHandle(svc);
        }
        finally { CloseServiceHandle(scm); }
    }

    public static void Start(string name)
    {
        var scm = OpenScm();
        try
        {
            var svc = OpenServiceW(scm, name, SERVICE_ALL_ACCESS);
            if (svc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), $"OpenService {name}");
            try
            {
                if (!StartServiceW(svc, 0, IntPtr.Zero))
                {
                    var err = Marshal.GetLastWin32Error();
                    if (err != ERROR_SERVICE_ALREADY_RUNNING) throw new Win32Exception(err, $"StartService {name}");
                }
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }
}
