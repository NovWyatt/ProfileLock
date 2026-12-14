using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ProfileLock.Core;

public sealed class BrowserWindowInfo
{
    public IntPtr Hwnd { get; init; }
    public int ProcessId { get; init; }
    public string ProcessPath { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Aumid { get; init; }
    public bool IsVisible { get; init; }
}

public static class WindowInterop
{
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint EVENT_OBJECT_SHOW = 0x8002;
    public const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
    public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_CLOSE = 0xF060;
    private const int SW_HIDE = 0;
    private const ushort VT_LPWSTR = 31;

    private static readonly Guid IID_IPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly PropertyKey PKEY_AppUserModel_ID = new(
        new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        5);

    private static readonly HashSet<string> ChromiumExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe",
        "msedge.exe",
        "brave.exe",
        "vivaldi.exe",
        "browser.exe"
    };

    public delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    public static bool IsChromiumExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string fileName = Path.GetFileName(path);
        return ChromiumExeNames.Contains(fileName);
    }

    public static bool IsChromiumTopLevelClass(string? className)
    {
        return string.Equals(className, "Chrome_WidgetWin_1", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsProtectedAumidEligible(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return false;
        if (aumid.Contains("Guest Profile", StringComparison.OrdinalIgnoreCase)) return false;
        if (aumid.Contains("System Profile", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    public static bool IsWindowAlive(IntPtr hwnd)
    {
        return hwnd != IntPtr.Zero && IsWindow(hwnd);
    }

    public static int? GetParentProcessId(int processId)
    {
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snapshot, ref entry))
            {
                return null;
            }

            do
            {
                if ((int)entry.th32ProcessID == processId)
                {
                    return (int)entry.th32ParentProcessID;
                }
            } while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return null;
    }

    public static string? GetProcessImagePath(int processId)
    {
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (hProc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var sb = new StringBuilder(1024);
            uint len = (uint)sb.Capacity;
            if (QueryFullProcessImageNameW(hProc, 0, sb, ref len))
            {
                return sb.ToString(0, (int)len);
            }
            return null;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    public static bool TryGetWindowAppUserModelId(IntPtr hwnd, out string? aumid)
    {
        aumid = null;
        if (hwnd == IntPtr.Zero) return false;

        Guid iid = IID_IPropertyStore;
        int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out IPropertyStore? store);
        if (hr != 0 || store is null)
        {
            return false;
        }

        try
        {
            PropertyKey key = PKEY_AppUserModel_ID;
            hr = store.GetValue(ref key, out PropVariant pv);
            if (hr != 0)
            {
                return false;
            }

            try
            {
                if (pv.vt == VT_LPWSTR && pv.ptr != IntPtr.Zero)
                {
                    aumid = Marshal.PtrToStringUni(pv.ptr);
                    return !string.IsNullOrWhiteSpace(aumid);
                }
                return false;
            }
            finally
            {
                _ = PropVariantClear(ref pv);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    public static BrowserWindowInfo? InspectBrowserWindow(IntPtr hwnd, bool requireVisible = true)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return null;
        bool visible = IsWindowVisible(hwnd);
        if (requireVisible && !visible) return null;

        string className = GetWindowClassName(hwnd);
        if (!IsChromiumTopLevelClass(className))
        {
            return null;
        }

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;

        int pidInt = (int)pid;
        string? exePath = GetProcessImagePath(pidInt);
        if (!IsChromiumExecutable(exePath))
        {
            return null;
        }

        string title = GetWindowTitle(hwnd);
        TryGetWindowAppUserModelId(hwnd, out string? aumid);

        return new BrowserWindowInfo
        {
            Hwnd = hwnd,
            ProcessId = pidInt,
            ProcessPath = exePath ?? string.Empty,
            ClassName = className,
            Title = title,
            Aumid = aumid,
            IsVisible = visible
        };
    }

    public static List<BrowserWindowInfo> EnumerateBrowserWindows(bool includeHidden = false)
    {
        var results = new List<BrowserWindowInfo>();
        var pidPathCache = new Dictionary<int, string?>();

        EnumWindows((hwnd, lParam) =>
        {
            bool visible = IsWindowVisible(hwnd);
            if (!includeHidden && !visible)
            {
                return true;
            }

            string className = GetWindowClassName(hwnd);
            if (!IsChromiumTopLevelClass(className))
            {
                return true;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
            {
                return true;
            }

            int pidInt = (int)pid;
            if (!pidPathCache.TryGetValue(pidInt, out string? exePath))
            {
                exePath = GetProcessImagePath(pidInt);
                pidPathCache[pidInt] = exePath;
            }

            if (!IsChromiumExecutable(exePath))
            {
                return true;
            }

            string title = GetWindowTitle(hwnd);
            TryGetWindowAppUserModelId(hwnd, out string? aumid);

            results.Add(new BrowserWindowInfo
            {
                Hwnd = hwnd,
                ProcessId = pidInt,
                ProcessPath = exePath ?? string.Empty,
                ClassName = className,
                Title = title,
                Aumid = aumid,
                IsVisible = visible
            });

            return true;
        }, IntPtr.Zero);

        return results;
    }

    /// <summary>
    /// Returns true if any visible Chromium top-level window belonging to <paramref name="browserExePath"/>
    /// is NOT locked (e.g., Guest Mode, another unlocked profile, or the Profile Picker).
    /// </summary>
    public static bool HasAnyNonLockedBrowserWindow(
        string browserExePath,
        IReadOnlySet<string> lockedAumids,
        IReadOnlySet<IntPtr> pendingCloseHwnds)
    {
        if (string.IsNullOrWhiteSpace(browserExePath))
        {
            return true; // Fail safe: do not terminate processes when path is unknown.
        }

        foreach (var win in EnumerateBrowserWindows(includeHidden: false))
        {
            if (!string.Equals(win.ProcessPath, browserExePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (pendingCloseHwnds.Contains(win.Hwnd))
            {
                continue;
            }
            if (!string.IsNullOrWhiteSpace(win.Aumid) && lockedAumids.Contains(win.Aumid))
            {
                continue;
            }
            // Ignore empty/untitled invisible-like zero-size helper windows.
            if (string.IsNullOrWhiteSpace(win.Title) && string.IsNullOrWhiteSpace(win.Aumid))
            {
                continue;
            }
            return true;
        }

        return false;
    }

    public static bool HasAnyRunningBrowserProcess(string? browserExePath)
    {
        if (string.IsNullOrWhiteSpace(browserExePath)) return false;
        string procName = Path.GetFileNameWithoutExtension(browserExePath);
        if (string.IsNullOrWhiteSpace(procName)) return false;

        foreach (var proc in Process.GetProcessesByName(procName))
        {
            using (proc)
            {
                string? path = GetProcessImagePath(proc.Id);
                if (string.Equals(path, browserExePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Terminates all processes matching <paramref name="browserExePath"/> (browser, renderers, audio service).
    /// Call ONLY when <see cref="HasAnyNonLockedBrowserWindow"/> is false so Guest/other profiles are never disrupted.
    /// </summary>
    public static int TerminateBrowserProcesses(string? browserExePath)
    {
        if (string.IsNullOrWhiteSpace(browserExePath) || !IsChromiumExecutable(browserExePath))
        {
            return 0;
        }

        string procName = Path.GetFileNameWithoutExtension(browserExePath);
        if (string.IsNullOrWhiteSpace(procName)) return 0;

        int killed = 0;
        foreach (var proc in Process.GetProcessesByName(procName))
        {
            using (proc)
            {
                try
                {
                    string? path = GetProcessImagePath(proc.Id);
                    if (!string.Equals(path, browserExePath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    proc.Kill(entireProcessTree: false);
                    killed++;
                }
                catch
                {
                    // Process may have exited already.
                }
            }
        }
        return killed;
    }

    public static bool HideAndCloseWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;

        // Also hide and close any owned modal popup (e.g. beforeunload or multi-tab close warning).
        IntPtr popup = GetLastActivePopup(hwnd);
        if (popup != IntPtr.Zero && popup != hwnd && IsWindow(popup))
        {
            _ = ShowWindow(popup, SW_HIDE);
            _ = PostMessageW(popup, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        _ = ShowWindow(hwnd, SW_HIDE);
        _ = EnableWindow(hwnd, false);
        bool sentClose = PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        _ = PostMessageW(hwnd, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero);
        return sentClose;
    }

    public static TimeSpan GetSystemIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }
        uint tickNow = unchecked((uint)Environment.TickCount64);
        uint elapsedMs = unchecked(tickNow - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    public static IntPtr InstallWinEventHook(uint eventMin, uint eventMax, WinEventDelegate callback)
    {
        return SetWinEventHook(
            eventMin,
            eventMax,
            IntPtr.Zero,
            callback,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public static void RemoveWinEventHook(IntPtr hookHandle)
    {
        if (hookHandle != IntPtr.Zero)
        {
            _ = UnhookWinEvent(hookHandle);
        }
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        int len = GetWindowTextLengthW(hwnd);
        if (len <= 0 || len > 4096) return string.Empty;
        var sb = new StringBuilder(len + 1);
        int copied = GetWindowTextW(hwnd, sb, sb.Capacity);
        return copied > 0 ? sb.ToString(0, copied) : string.Empty;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int copied = GetClassNameW(hwnd, sb, sb.Capacity);
        return copied > 0 ? sb.ToString(0, copied) : string.Empty;
    }

    // --- Win32 / COM P/Invoke Declarations ---

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;

        public PropertyKey(Guid fmtid, uint pid)
        {
            this.fmtid = fmtid;
            this.pid = pid;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr ptr;
        public IntPtr ptr2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);

        [PreserveSig]
        int GetAt(uint iProp, out PropertyKey pkey);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant pv);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant pv);

        [PreserveSig]
        int Commit();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(
        IntPtr hwnd,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        StringBuilder lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
