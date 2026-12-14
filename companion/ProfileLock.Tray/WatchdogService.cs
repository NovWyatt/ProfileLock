using ProfileLock.Core;

namespace ProfileLock.Tray;

public sealed class WatchdogService : IDisposable
{
    private sealed class PendingCloseEntry
    {
        public IntPtr Hwnd { get; init; }
        public string BrowserExePath { get; init; } = string.Empty;
        public string ProfileTag { get; init; } = string.Empty;
        public string Aumid { get; init; } = string.Empty;
        public bool GracefulLockMode { get; init; }
        public DateTimeOffset FirstInterceptedUtc { get; init; }
        public DateTimeOffset LastRetryUtc { get; set; }
    }

    private static readonly TimeSpan GracefulLockTimeout = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan BackgroundCleanupDelay = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan RetryCloseInterval = TimeSpan.FromMilliseconds(150);

    private readonly StateStore _store;
    private readonly System.Windows.Forms.Timer _sweepTimer;
    private readonly WindowInterop.WinEventDelegate _winEventCallback;
    private readonly IntPtr _showEventHook;
    private readonly IntPtr _fgEventHook;
    private readonly IntPtr _nameEventHook;

    private readonly Dictionary<IntPtr, PendingCloseEntry> _pendingCloseWindows = new();
    private readonly Dictionary<string, DateTimeOffset> _pendingBackgroundProcessCleanup = new(StringComparer.OrdinalIgnoreCase);

    private DateTimeOffset _suppressGatePromptUntilUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastGateNotifyUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastIdleCheckUtc = DateTimeOffset.MinValue;
    private bool _idleTriggeredForCurrentIdlePeriod;

    public event Action<ProtectedProfileRecord>? LockedProfileAccessBlocked;
    public event Action<string>? IdleLockRequested;

    public WatchdogService(StateStore store)
    {
        _store = store;

        // Keep delegate strongly rooted for the lifetime of the WinEvent hooks.
        _winEventCallback = OnWinEvent;
        _showEventHook = WindowInterop.InstallWinEventHook(
            WindowInterop.EVENT_OBJECT_SHOW,
            WindowInterop.EVENT_OBJECT_SHOW,
            _winEventCallback);
        _fgEventHook = WindowInterop.InstallWinEventHook(
            WindowInterop.EVENT_SYSTEM_FOREGROUND,
            WindowInterop.EVENT_SYSTEM_FOREGROUND,
            _winEventCallback);
        _nameEventHook = WindowInterop.InstallWinEventHook(
            WindowInterop.EVENT_OBJECT_NAMECHANGE,
            WindowInterop.EVENT_OBJECT_NAMECHANGE,
            _winEventCallback);

        // Fast 100ms sweep tracks pending hidden windows (IsWindow) and catches late AUMID assignment.
        _sweepTimer = new System.Windows.Forms.Timer { Interval = 100 };
        _sweepTimer.Tick += (_, _) => OnSweepTick();
        _sweepTimer.Start();
    }

    public void SuppressGatePromptFor(TimeSpan duration)
    {
        var until = DateTimeOffset.UtcNow + duration;
        if (until > _suppressGatePromptUntilUtc)
        {
            _suppressGatePromptUntilUtc = until;
        }
    }

    public void ClearPendingForBrowser(string? browserExePath)
    {
        if (string.IsNullOrWhiteSpace(browserExePath)) return;

        _pendingBackgroundProcessCleanup.Remove(browserExePath);
        foreach (var kv in _pendingCloseWindows.ToList())
        {
            if (string.Equals(kv.Value.BrowserExePath, browserExePath, StringComparison.OrdinalIgnoreCase))
            {
                _pendingCloseWindows.Remove(kv.Key);
            }
        }
    }

    public int CloseLockedProfileWindowsNow(string? specificProfileTag = null, bool suppressGatePrompt = true)
    {
        if (suppressGatePrompt)
        {
            SuppressGatePromptFor(TimeSpan.FromSeconds(3));
        }

        var state = _store.Load();
        var targets = state.Profiles.Values
            .Where(p => p.IsLocked &&
                        WindowInterop.IsProtectedAumidEligible(p.WindowAumid) &&
                        (specificProfileTag is null || string.Equals(p.ProfileTag, specificProfileTag, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (targets.Count == 0) return 0;

        var now = DateTimeOffset.UtcNow;
        int closedCount = 0;

        foreach (var win in WindowInterop.EnumerateBrowserWindows(includeHidden: false))
        {
            if (!WindowInterop.IsProtectedAumidEligible(win.Aumid)) continue;
            var matched = targets.FirstOrDefault(t => string.Equals(t.WindowAumid, win.Aumid, StringComparison.OrdinalIgnoreCase));
            if (matched is null) continue;

            if (WindowInterop.HideAndCloseWindow(win.Hwnd))
            {
                closedCount++;
            }

            _pendingCloseWindows[win.Hwnd] = new PendingCloseEntry
            {
                Hwnd = win.Hwnd,
                BrowserExePath = win.ProcessPath,
                ProfileTag = matched.ProfileTag,
                Aumid = win.Aumid!,
                GracefulLockMode = true,
                FirstInterceptedUtc = now,
                LastRetryUtc = now
            };

            if (!string.IsNullOrWhiteSpace(win.ProcessPath))
            {
                // Ensure lingering background-mode / audio processes are also cleaned up if no other profile is open.
                _pendingBackgroundProcessCleanup[win.ProcessPath] = now + BackgroundCleanupDelay;
            }
        }

        return closedCount;
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero || idObject != 0)
        {
            return;
        }

        try
        {
            var state = _store.Load();
            if (!state.WatchdogEnabled)
            {
                return;
            }

            var win = WindowInterop.InspectBrowserWindow(hwnd, requireVisible: true);
            if (win is null || !WindowInterop.IsProtectedAumidEligible(win.Aumid))
            {
                return;
            }

            var lockedProfiles = GetLockedProfiles(state);
            if (lockedProfiles.Count == 0) return;

            var matched = lockedProfiles.FirstOrDefault(p =>
                string.Equals(p.WindowAumid, win.Aumid, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                InterceptLockedWindow(state, lockedProfiles, matched, win);
            }
        }
        catch
        {
            // Never throw inside a WinEvent callback.
        }
    }

    private void OnSweepTick()
    {
        try
        {
            var state = _store.Load();
            var now = DateTimeOffset.UtcNow;

            if ((now - _lastIdleCheckUtc) >= TimeSpan.FromSeconds(2))
            {
                _lastIdleCheckUtc = now;
                CheckWindowsIdleAutoLock(state);
            }

            if (!state.WatchdogEnabled)
            {
                _pendingCloseWindows.Clear();
                _pendingBackgroundProcessCleanup.Clear();
                return;
            }

            var lockedProfiles = GetLockedProfiles(state);
            var lockedAumids = BuildLockedAumidSet(lockedProfiles);

            // 1. Track every previously hidden window using IsWindowAlive (never lose a hidden window!).
            ProcessPendingCloseWindows(lockedAumids, now);

            // 2. Clean up lingering browser background/audio processes after graceful lock when no other profile is open.
            ProcessPendingBackgroundCleanups(lockedAumids, now);

            if (lockedProfiles.Count == 0)
            {
                return;
            }

            // 3. Catch any newly visible locked profile windows whose AUMID settled after ShowWindow.
            foreach (var win in WindowInterop.EnumerateBrowserWindows(includeHidden: false))
            {
                if (!WindowInterop.IsProtectedAumidEligible(win.Aumid)) continue;
                var matched = lockedProfiles.FirstOrDefault(p =>
                    string.Equals(p.WindowAumid, win.Aumid, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    InterceptLockedWindow(state, lockedProfiles, matched, win);
                }
            }
        }
        catch
        {
            // Keep sweep loop resilient against transient Win32 errors.
        }
    }

    private void InterceptLockedWindow(
        CompanionState state,
        List<ProtectedProfileRecord> lockedProfiles,
        ProtectedProfileRecord matchedProfile,
        BrowserWindowInfo win)
    {
        var now = DateTimeOffset.UtcNow;
        bool isExplicitLockGrace = now < _suppressGatePromptUntilUtc;

        _ = WindowInterop.HideAndCloseWindow(win.Hwnd);

        if (!_pendingCloseWindows.ContainsKey(win.Hwnd))
        {
            _pendingCloseWindows[win.Hwnd] = new PendingCloseEntry
            {
                Hwnd = win.Hwnd,
                BrowserExePath = win.ProcessPath,
                ProfileTag = matchedProfile.ProfileTag,
                Aumid = win.Aumid!,
                GracefulLockMode = isExplicitLockGrace,
                FirstInterceptedUtc = now,
                LastRetryUtc = now
            };
        }

        // On unauthorized open while locked: if NO Guest Mode or other unlocked profile window is open,
        // terminate the browser process tree immediately so restored tabs (e.g. YouTube) NEVER play audio!
        if (!isExplicitLockGrace && !string.IsNullOrWhiteSpace(win.ProcessPath))
        {
            var lockedAumids = BuildLockedAumidSet(lockedProfiles);
            var pendingSet = new HashSet<IntPtr>(_pendingCloseWindows.Keys);
            bool hasOtherWindow = WindowInterop.HasAnyNonLockedBrowserWindow(win.ProcessPath, lockedAumids, pendingSet);

            if (!hasOtherWindow)
            {
                int killed = WindowInterop.TerminateBrowserProcesses(win.ProcessPath);
                if (killed > 0)
                {
                    ClearPendingForBrowser(win.ProcessPath);
                }
            }
        }

        if (!isExplicitLockGrace && (now - _lastGateNotifyUtc) >= TimeSpan.FromMilliseconds(900))
        {
            _lastGateNotifyUtc = now;

            _store.Update(s =>
            {
                StateStore.AppendAudit(
                    s,
                    matchedProfile.ProfileTag,
                    "gate_blocked_access",
                    $"Chặn mở profile đang khóa '{matchedProfile.ProfileLabel}' ({win.Aumid})");
            });

            LockedProfileAccessBlocked?.Invoke(matchedProfile);
        }
    }

    private void ProcessPendingCloseWindows(HashSet<string> lockedAumids, DateTimeOffset now)
    {
        if (_pendingCloseWindows.Count == 0) return;

        var pendingHwndSet = new HashSet<IntPtr>(_pendingCloseWindows.Keys);

        foreach (var kv in _pendingCloseWindows.ToList())
        {
            IntPtr hwnd = kv.Key;
            PendingCloseEntry entry = kv.Value;

            if (!WindowInterop.IsWindowAlive(hwnd))
            {
                _pendingCloseWindows.Remove(hwnd);
                continue;
            }

            // If the profile was unlocked meanwhile, stop trying to close it.
            if (!lockedAumids.Contains(entry.Aumid))
            {
                _pendingCloseWindows.Remove(hwnd);
                continue;
            }

            bool hasOtherWindow = WindowInterop.HasAnyNonLockedBrowserWindow(entry.BrowserExePath, lockedAumids, pendingHwndSet);
            bool timedOutGraceful = !entry.GracefulLockMode || (now - entry.FirstInterceptedUtc) >= GracefulLockTimeout;

            if (!hasOtherWindow && timedOutGraceful)
            {
                // Window refused to close (e.g. multi-tab close warning / beforeunload / YouTube).
                // Safe to terminate because zero Guest/other-profile windows are open.
                int killed = WindowInterop.TerminateBrowserProcesses(entry.BrowserExePath);
                if (killed > 0)
                {
                    ClearPendingForBrowser(entry.BrowserExePath);
                    continue;
                }
            }

            if ((now - entry.LastRetryUtc) >= RetryCloseInterval)
            {
                entry.LastRetryUtc = now;
                _ = WindowInterop.HideAndCloseWindow(hwnd);
            }
        }
    }

    private void ProcessPendingBackgroundCleanups(HashSet<string> lockedAumids, DateTimeOffset now)
    {
        if (_pendingBackgroundProcessCleanup.Count == 0) return;

        var pendingHwndSet = new HashSet<IntPtr>(_pendingCloseWindows.Keys);

        foreach (var kv in _pendingBackgroundProcessCleanup.ToList())
        {
            if (now < kv.Value) continue;

            string exePath = kv.Key;
            _pendingBackgroundProcessCleanup.Remove(exePath);

            // Only terminate lingering background/audio processes if NO unlocked/Guest browser window is open.
            if (!WindowInterop.HasAnyNonLockedBrowserWindow(exePath, lockedAumids, pendingHwndSet) &&
                WindowInterop.HasAnyRunningBrowserProcess(exePath))
            {
                _ = WindowInterop.TerminateBrowserProcesses(exePath);
            }
        }
    }

    private void CheckWindowsIdleAutoLock(CompanionState state)
    {
        if (!state.IdleLockEnabled)
        {
            _idleTriggeredForCurrentIdlePeriod = false;
            return;
        }

        int minutes = Math.Clamp(state.IdleLockMinutes, 1, 240);
        TimeSpan idle = WindowInterop.GetSystemIdleTime();
        if (idle < TimeSpan.FromMinutes(minutes))
        {
            _idleTriggeredForCurrentIdlePeriod = false;
            return;
        }

        if (_idleTriggeredForCurrentIdlePeriod)
        {
            return;
        }

        bool anyUnlocked = state.Profiles.Values.Any(p => !p.IsLocked && p.HasVerifier);
        if (anyUnlocked)
        {
            _idleTriggeredForCurrentIdlePeriod = true;
            IdleLockRequested?.Invoke($"windows_idle_{minutes}m");
        }
    }

    private static List<ProtectedProfileRecord> GetLockedProfiles(CompanionState state)
    {
        return state.Profiles.Values
            .Where(p => p.IsLocked && WindowInterop.IsProtectedAumidEligible(p.WindowAumid))
            .ToList();
    }

    private static HashSet<string> BuildLockedAumidSet(IEnumerable<ProtectedProfileRecord> lockedProfiles)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in lockedProfiles)
        {
            if (!string.IsNullOrWhiteSpace(p.WindowAumid))
            {
                set.Add(p.WindowAumid);
            }
        }
        return set;
    }

    public void Dispose()
    {
        _sweepTimer.Stop();
        _sweepTimer.Dispose();
        WindowInterop.RemoveWinEventHook(_showEventHook);
        WindowInterop.RemoveWinEventHook(_fgEventHook);
        WindowInterop.RemoveWinEventHook(_nameEventHook);
    }
}
