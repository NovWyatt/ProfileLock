using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using ProfileLock.Core;

namespace ProfileLock.Tray;

public sealed class TrayContext : ApplicationContext
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_LOCK = 0x504C;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_L = 0x4C;

    private readonly StateStore _store = new();
    private readonly WatchdogService _watchdog;
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusItem;
    private readonly HotkeyMessageWindow _hotkeyWindow;
    private readonly SynchronizationContext _uiContext;

    private readonly Icon _greenIcon;
    private readonly Icon _redIcon;
    private readonly Icon _grayIcon;

    private SettingsForm? _settingsForm;
    private UnlockGateForm? _activeUnlockGate;
    private bool _hotkeyRegistered;

    public TrayContext()
    {
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _greenIcon = CreateStatusIcon(Color.FromArgb(22, 163, 74));
        _redIcon = CreateStatusIcon(Color.FromArgb(220, 38, 38));
        _grayIcon = CreateStatusIcon(Color.FromArgb(59, 130, 246));

        _statusItem = new ToolStripMenuItem("ProfileLock: Đang khởi tạo…") { Enabled = false };
        var lockAllItem = new ToolStripMenuItem("Khóa Profile ngay (Ctrl+Alt+L)", null, (_, _) => TriggerLockAll("tray_menu"));
        var addProfileItem = new ToolStripMenuItem("Thêm Profile trình duyệt…", null, (_, _) => ShowSettingsAndAdd());

        var guestMenu = new ToolStripMenuItem("Mở chế độ Khách (Guest Mode)");
        PopulateGuestSubMenu(guestMenu);

        var settingsItem = new ToolStripMenuItem("Cài đặt && Quản lý Profile…", null, (_, _) => ShowSettings());
        var exitItem = new ToolStripMenuItem("Thoát ProfileLock", null, (_, _) => TryExit());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(lockAllItem);
        menu.Items.Add(addProfileItem);
        menu.Items.Add(guestMenu);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _grayIcon,
            Text = "ProfileLock — Bảo vệ Profile Trình Duyệt",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ShowSettings();

        _hotkeyWindow = new HotkeyMessageWindow(() => TriggerLockAll("global_hotkey"));

        _watchdog = new WatchdogService(_store);
        _watchdog.LockedProfileAccessBlocked += profile =>
        {
            _uiContext.Post(_ => ShowUnlockGate(profile), null);
        };
        _watchdog.IdleLockRequested += reason =>
        {
            _uiContext.Post(_ => TriggerLockAll(reason), null);
        };

        SystemEvents.SessionSwitch += OnSessionSwitch;
        ApplyHotkeySetting();
        RefreshTrayStatus();

        if (_store.Load().Profiles.Count == 0)
        {
            ShowSettings();
        }
    }

    private void PopulateGuestSubMenu(ToolStripMenuItem guestMenu)
    {
        var browsers = BrowserDiscovery.FindInstalledBrowsers();
        if (browsers.Count == 0)
        {
            guestMenu.DropDownItems.Add(new ToolStripMenuItem("Không tìm thấy trình duyệt Chromium") { Enabled = false });
            return;
        }

        foreach (var browser in browsers)
        {
            var captured = browser;
            guestMenu.DropDownItems.Add(new ToolStripMenuItem(captured.Name, null, (_, _) =>
            {
                var (ok, error) = BrowserDiscovery.LaunchGuestMode(captured.ExePath);
                if (!ok && !string.IsNullOrWhiteSpace(error))
                {
                    _notifyIcon.ShowBalloonTip(4000, "ProfileLock", error, ToolTipIcon.Error);
                }
            }));
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason != SessionSwitchReason.SessionLock)
        {
            return;
        }
        var state = _store.Load();
        if (state.AutoLockOnWindowsLock)
        {
            TriggerLockAll("windows_win_l");
        }
    }

    private void TriggerLockAll(string reason, string? specificProfileTag = null)
    {
        _watchdog.SuppressGatePromptFor(TimeSpan.FromSeconds(3));

        int lockedNow = _store.Update(state =>
        {
            int count = 0;
            foreach (var rec in state.Profiles.Values)
            {
                if (specificProfileTag is not null &&
                    !string.Equals(rec.ProfileTag, specificProfileTag, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (rec.HasVerifier && !rec.IsLocked)
                {
                    rec.IsLocked = true;
                    rec.LockedAtUtc = DateTimeOffset.UtcNow;
                    StateStore.AppendAudit(state, rec.ProfileTag, "lock", reason);
                    count++;
                }
            }
            return count;
        });

        int closed = _watchdog.CloseLockedProfileWindowsNow(specificProfileTag, suppressGatePrompt: true);
        RefreshTrayStatus();

        if (closed > 0 || lockedNow > 0)
        {
            _notifyIcon.ShowBalloonTip(
                2500,
                "ProfileLock — Đã khóa",
                "Profile trình duyệt đã được khóa. Người khác có thể dùng chế độ Khách hoặc profile khác.",
                ToolTipIcon.Info);
        }
    }

    private void ShowUnlockGate(ProtectedProfileRecord profile)
    {
        if (_activeUnlockGate is { IsDisposed: false, Visible: true })
        {
            _activeUnlockGate.TopMost = true;
            _activeUnlockGate.BringToFront();
            _activeUnlockGate.Activate();
            return;
        }

        _activeUnlockGate = new UnlockGateForm(_store, _watchdog, profile, RefreshTrayStatus);
        _activeUnlockGate.FormClosed += (_, _) =>
        {
            _activeUnlockGate = null;
            RefreshTrayStatus();
        };
        _activeUnlockGate.Show();
        _activeUnlockGate.BringToFront();
        _activeUnlockGate.Activate();
    }

    private void RefreshTrayStatus()
    {
        var state = _store.Load();
        int totalProfiles = state.Profiles.Count;
        int lockedCount = state.Profiles.Values.Count(p => p.IsLocked);

        if (lockedCount > 0)
        {
            _notifyIcon.Icon = _redIcon;
            _statusItem.Text = $"ProfileLock: ĐANG KHÓA ({lockedCount}/{totalProfiles} profile)";
            _notifyIcon.Text = $"ProfileLock — {lockedCount} profile đang được khóa";
        }
        else if (totalProfiles > 0)
        {
            _notifyIcon.Icon = _greenIcon;
            _statusItem.Text = $"ProfileLock: Đang bảo vệ {totalProfiles} profile";
            _notifyIcon.Text = $"ProfileLock — Sẵn sàng bảo vệ {totalProfiles} profile";
        }
        else
        {
            _notifyIcon.Icon = _grayIcon;
            _statusItem.Text = "ProfileLock: Chưa thêm profile nào";
            _notifyIcon.Text = "ProfileLock — Bấm đúp để chọn profile cần khóa";
        }

        if (_settingsForm is { IsDisposed: false, Visible: true })
        {
            _settingsForm.ReloadData();
        }
    }

    private void ApplyHotkeySetting()
    {
        var state = _store.Load();
        if (state.GlobalHotkeyEnabled && !_hotkeyRegistered)
        {
            _hotkeyRegistered = RegisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_LOCK, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_L);
        }
        else if (!state.GlobalHotkeyEnabled && _hotkeyRegistered)
        {
            UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_LOCK);
            _hotkeyRegistered = false;
        }
    }

    private void ShowSettingsAndAdd()
    {
        ShowSettings();
        using var wizard = new AddProfileForm(_store);
        if (wizard.ShowDialog(_settingsForm) == DialogResult.OK)
        {
            RefreshTrayStatus();
        }
    }

    private void ShowSettings()
    {
        if (_settingsForm is null || _settingsForm.IsDisposed)
        {
            _settingsForm = new SettingsForm(
                _store,
                onSettingsChanged: () =>
                {
                    ApplyHotkeySetting();
                    RefreshTrayStatus();
                },
                onLockProfileRequested: tag => TriggerLockAll("settings_button", tag),
                onUnlockProfileRequested: rec => ShowUnlockGate(rec));
            _settingsForm.Show();
        }
        else
        {
            _settingsForm.ReloadData();
            _settingsForm.BringToFront();
            _settingsForm.Activate();
        }
    }

    private void TryExit()
    {
        if (!PasswordPromptForm.PromptIfLocked(_store, "thoát ProfileLock"))
        {
            return;
        }
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            if (_hotkeyRegistered)
            {
                UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_LOCK);
                _hotkeyRegistered = false;
            }
            _hotkeyWindow.DestroyHandle();
            _watchdog.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _activeUnlockGate?.Dispose();
            _settingsForm?.Dispose();
            _greenIcon.Dispose();
            _redIcon.Dispose();
            _grayIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Icon CreateStatusIcon(Color accentColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(accentColor);
        g.FillEllipse(bgBrush, 2, 2, 28, 28);

        using var whitePen = new Pen(Color.White, 2.8f);
        g.DrawArc(whitePen, 10.5f, 7f, 11f, 10f, 180, 180);
        g.DrawLine(whitePen, 10.5f, 12f, 10.5f, 16f);
        g.DrawLine(whitePen, 21.5f, 12f, 21.5f, 16f);

        using var whiteBrush = new SolidBrush(Color.White);
        g.FillRectangle(whiteBrush, 8, 15, 16, 11);

        using var khBrush = new SolidBrush(accentColor);
        g.FillEllipse(khBrush, 14, 18, 4, 4);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private sealed class HotkeyMessageWindow : NativeWindow
    {
        private readonly Action _onHotkey;

        public HotkeyMessageWindow(Action onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID_LOCK)
            {
                _onHotkey();
                return;
            }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
