using ProfileLock.Core;

namespace ProfileLock.Tray;

public sealed class SettingsForm : Form
{
    private readonly StateStore _store;
    private readonly Action _onSettingsChanged;
    private readonly Action<string> _onLockProfileRequested;
    private readonly Action<ProtectedProfileRecord> _onUnlockProfileRequested;

    private readonly ListView _profilesList;
    private readonly ListView _auditList;
    private readonly CheckBox _chkAutoStart;
    private readonly CheckBox _chkWinLock;
    private readonly CheckBox _chkHotkey;
    private readonly CheckBox _chkWatchdog;
    private readonly CheckBox _chkIdleLock;
    private readonly NumericUpDown _numIdleMinutes;
    private readonly Label _statusBanner;

    private bool _loading;

    public SettingsForm(
        StateStore store,
        Action onSettingsChanged,
        Action<string> onLockProfileRequested,
        Action<ProtectedProfileRecord> onUnlockProfileRequested)
    {
        _store = store;
        _onSettingsChanged = onSettingsChanged;
        _onLockProfileRequested = onLockProfileRequested;
        _onUnlockProfileRequested = onUnlockProfileRequested;

        Text = "ProfileLock — Khóa Profile Trình Duyệt (Windows)";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(780, 585);
        MinimumSize = new Size(720, 520);
        BackColor = Color.FromArgb(15, 23, 42);
        ForeColor = Color.FromArgb(241, 245, 249);
        Font = new Font("Segoe UI", 9.5f);

        var header = new Label
        {
            Text = "ProfileLock — Bảo mật Profile Brave / Chrome / Edge",
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            Location = new Point(16, 12),
            AutoSize = true
        };

        var subHeader = new Label
        {
            Text = "Chạy thuần trên Windows (không cài Extension vào trình duyệt). Khi khóa, người khác vẫn mở được chế độ Khách hoặc Profile khác.",
            ForeColor = Color.FromArgb(148, 163, 184),
            Location = new Point(18, 40),
            AutoSize = true
        };

        var addProfileBtn = new Button
        {
            Text = "+ Thêm Profile trình duyệt đang mở",
            Location = new Point(16, 68),
            Size = new Size(255, 34),
            BackColor = Color.FromArgb(22, 163, 74),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat
        };
        addProfileBtn.FlatAppearance.BorderSize = 0;
        addProfileBtn.Click += (_, _) => OpenAddProfileWizard();

        var lockSelectedBtn = new Button
        {
            Text = "Khóa Profile chọn",
            Location = new Point(280, 68),
            Size = new Size(145, 34),
            BackColor = Color.FromArgb(220, 38, 38),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        lockSelectedBtn.FlatAppearance.BorderSize = 0;
        lockSelectedBtn.Click += (_, _) => LockSelectedProfile();

        var unlockSelectedBtn = new Button
        {
            Text = "Mở khóa…",
            Location = new Point(433, 68),
            Size = new Size(110, 34),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        unlockSelectedBtn.FlatAppearance.BorderSize = 0;
        unlockSelectedBtn.Click += (_, _) => UnlockSelectedProfile();

        var removeSelectedBtn = new Button
        {
            Text = "Xóa",
            Location = new Point(551, 68),
            Size = new Size(80, 34),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        removeSelectedBtn.FlatAppearance.BorderSize = 0;
        removeSelectedBtn.Click += (_, _) => RemoveSelectedProfile();

        _profilesList = new ListView
        {
            Location = new Point(16, 110),
            Size = new Size(748, 130),
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            GridLines = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.FromArgb(241, 245, 249),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        _profilesList.Columns.Add("Profile", 190);
        _profilesList.Columns.Add("Trình duyệt", 120);
        _profilesList.Columns.Add("Thư mục", 95);
        _profilesList.Columns.Add("Trạng thái", 110);
        _profilesList.Columns.Add("AppUserModelID (Windows)", 215);

        var optsGroup = new GroupBox
        {
            Text = "Tùy chọn khóa & Tự động bảo vệ",
            ForeColor = Color.FromArgb(203, 213, 225),
            Location = new Point(16, 248),
            Size = new Size(748, 126),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        _chkWatchdog = new CheckBox
        {
            Text = "Bật bảo vệ chủ động (chặn mở profile đang khóa + cắt tiến trình phát âm thanh ngầm)",
            Location = new Point(14, 24),
            AutoSize = true
        };
        _chkWinLock = new CheckBox
        {
            Text = "Tự động khóa Profile khi khóa máy Windows (Win+L)",
            Location = new Point(14, 54),
            AutoSize = true
        };
        _chkHotkey = new CheckBox
        {
            Text = "Phím tắt khóa nhanh toàn Windows: Ctrl+Alt+L",
            Location = new Point(14, 84),
            AutoSize = true
        };
        _chkAutoStart = new CheckBox
        {
            Text = "Tự khởi động cùng Windows",
            Location = new Point(430, 54),
            AutoSize = true
        };
        _chkIdleLock = new CheckBox
        {
            Text = "Tự khóa sau khi nhàn rỗi:",
            Location = new Point(430, 84),
            AutoSize = true
        };
        _numIdleMinutes = new NumericUpDown
        {
            Location = new Point(608, 82),
            Size = new Size(56, 24),
            Minimum = 1,
            Maximum = 240,
            Value = 10,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White
        };
        var minsLbl = new Label
        {
            Text = "phút",
            Location = new Point(668, 86),
            AutoSize = true
        };

        optsGroup.Controls.AddRange(new Control[]
        {
            _chkWatchdog, _chkWinLock, _chkHotkey, _chkAutoStart, _chkIdleLock, _numIdleMinutes, minsLbl
        });

        _chkAutoStart.CheckedChanged += (_, _) => OnToggleAutoStart();
        _chkWinLock.CheckedChanged += (_, _) => SaveBoolSettings();
        _chkHotkey.CheckedChanged += (_, _) => SaveBoolSettings();
        _chkIdleLock.CheckedChanged += (_, _) => SaveBoolSettings();
        _numIdleMinutes.ValueChanged += (_, _) => SaveBoolSettings();
        _chkWatchdog.CheckedChanged += (_, _) => OnToggleWatchdog();

        var auditLabel = new Label
        {
            Text = "Nhật ký khóa / chặn truy cập gần đây:",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Location = new Point(16, 384),
            AutoSize = true
        };

        _auditList = new ListView
        {
            Location = new Point(16, 408),
            Size = new Size(748, 128),
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.FromArgb(226, 232, 240),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        _auditList.Columns.Add("Thời gian", 150);
        _auditList.Columns.Add("Sự kiện", 160);
        _auditList.Columns.Add("Chi tiết", 420);

        _statusBanner = new Label
        {
            Location = new Point(16, 548),
            Size = new Size(630, 24),
            ForeColor = Color.FromArgb(110, 231, 183),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        var refreshBtn = new Button
        {
            Text = "Làm mới",
            Location = new Point(670, 542),
            Size = new Size(94, 30),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        refreshBtn.FlatAppearance.BorderSize = 0;
        refreshBtn.Click += (_, _) => ReloadData();

        Controls.AddRange(new Control[]
        {
            header, subHeader,
            addProfileBtn, lockSelectedBtn, unlockSelectedBtn, removeSelectedBtn,
            _profilesList, optsGroup, auditLabel, _auditList, _statusBanner, refreshBtn
        });

        ReloadData();
    }

    public void ReloadData()
    {
        _loading = true;
        try
        {
            var state = _store.Load();
            _chkAutoStart.Checked = NativeHostInstaller.IsAutoStartEnabled();
            _chkWatchdog.Checked = state.WatchdogEnabled;
            _chkWinLock.Checked = state.AutoLockOnWindowsLock;
            _chkHotkey.Checked = state.GlobalHotkeyEnabled;
            _chkIdleLock.Checked = state.IdleLockEnabled;
            _numIdleMinutes.Value = Math.Clamp(state.IdleLockMinutes, 1, 240);

            _profilesList.Items.Clear();
            foreach (var rec in state.Profiles.Values.OrderBy(p => p.ProfileLabel))
            {
                var item = new ListViewItem(rec.ProfileLabel) { Tag = rec.ProfileTag };
                item.SubItems.Add(string.IsNullOrWhiteSpace(rec.BrowserName) ? "Chưa rõ" : rec.BrowserName);
                item.SubItems.Add(string.IsNullOrWhiteSpace(rec.ProfileDirectory) ? "Default" : rec.ProfileDirectory);
                item.SubItems.Add(rec.IsLocked ? "ĐANG KHÓA" : "Đang mở");
                item.SubItems.Add(string.IsNullOrWhiteSpace(rec.WindowAumid) ? "(chưa ghi nhận)" : rec.WindowAumid);
                if (rec.IsLocked)
                {
                    item.ForeColor = Color.FromArgb(248, 113, 113);
                }
                _profilesList.Items.Add(item);
            }

            _auditList.Items.Clear();
            foreach (var entry in state.AuditLog.Take(50))
            {
                var item = new ListViewItem(entry.TimestampUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss"));
                item.SubItems.Add(entry.Event);
                item.SubItems.Add(entry.Detail);
                if (entry.Event.Contains("failed") || entry.Event.Contains("blocked"))
                {
                    item.ForeColor = Color.FromArgb(251, 191, 36);
                }
                _auditList.Items.Add(item);
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private string? GetSelectedProfileTag()
    {
        if (_profilesList.SelectedItems.Count == 0) return null;
        return _profilesList.SelectedItems[0].Tag as string;
    }

    private void OpenAddProfileWizard()
    {
        using var wizard = new AddProfileForm(_store);
        if (wizard.ShowDialog(this) == DialogResult.OK)
        {
            _statusBanner.Text = "Đã thêm profile bảo vệ. Nhấn Ctrl+Alt+L bất kỳ lúc nào để khóa ngay.";
            ReloadData();
            _onSettingsChanged();
        }
    }

    private void LockSelectedProfile()
    {
        string? tag = GetSelectedProfileTag();
        if (string.IsNullOrWhiteSpace(tag))
        {
            _statusBanner.Text = "Hãy chọn một profile trong danh sách trước.";
            return;
        }
        _onLockProfileRequested(tag);
        _statusBanner.Text = "Đã khóa profile đã chọn.";
        ReloadData();
    }

    private void UnlockSelectedProfile()
    {
        string? tag = GetSelectedProfileTag();
        if (string.IsNullOrWhiteSpace(tag))
        {
            _statusBanner.Text = "Hãy chọn một profile đang khóa trong danh sách.";
            return;
        }
        var state = _store.Load();
        if (!state.Profiles.TryGetValue(tag, out var rec)) return;
        if (!rec.IsLocked)
        {
            _statusBanner.Text = "Profile này hiện đang mở.";
            return;
        }
        _onUnlockProfileRequested(rec);
    }

    private void RemoveSelectedProfile()
    {
        string? tag = GetSelectedProfileTag();
        if (string.IsNullOrWhiteSpace(tag))
        {
            _statusBanner.Text = "Hãy chọn profile cần xóa khỏi danh sách bảo vệ.";
            return;
        }
        var state = _store.Load();
        if (!state.Profiles.TryGetValue(tag, out var rec)) return;

        if (rec.HasVerifier)
        {
            using var dlg = new PasswordPromptForm(
                "ProfileLock — Xác nhận gỡ bảo vệ",
                $"Nhập mật khẩu của '{rec.ProfileLabel}' để gỡ bảo vệ khỏi ProfileLock:",
                new[] { rec });
            if (dlg.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
        }

        _store.Update(s =>
        {
            s.Profiles.Remove(tag);
            StateStore.AppendAudit(s, tag, "profile_removed", $"Đã gỡ bảo vệ cho '{rec.ProfileLabel}'");
        });
        _statusBanner.Text = $"Đã gỡ '{rec.ProfileLabel}' khỏi danh sách bảo vệ.";
        ReloadData();
        _onSettingsChanged();
    }

    private void OnToggleAutoStart()
    {
        if (_loading) return;
        try
        {
            string? appExe = Environment.ProcessPath;
            NativeHostInstaller.SetAutoStart(_chkAutoStart.Checked, appExe);
            _statusBanner.Text = _chkAutoStart.Checked
                ? "Đã bật khởi động cùng Windows."
                : "Đã tắt khởi động cùng Windows.";
        }
        catch (Exception ex)
        {
            _statusBanner.Text = $"Lỗi cài đặt AutoStart: {ex.Message}";
        }
    }

    private void OnToggleWatchdog()
    {
        if (_loading) return;
        if (!_chkWatchdog.Checked && !PasswordPromptForm.PromptIfLocked(_store, "tắt chế độ bảo vệ chủ động"))
        {
            _loading = true;
            _chkWatchdog.Checked = true;
            _loading = false;
            return;
        }
        SaveBoolSettings();
    }

    private void SaveBoolSettings()
    {
        if (_loading) return;
        _store.Update(state =>
        {
            state.WatchdogEnabled = _chkWatchdog.Checked;
            state.AutoLockOnWindowsLock = _chkWinLock.Checked;
            state.GlobalHotkeyEnabled = _chkHotkey.Checked;
            state.IdleLockEnabled = _chkIdleLock.Checked;
            state.IdleLockMinutes = (int)_numIdleMinutes.Value;
        });
        _statusBanner.Text = "Đã lưu cài đặt.";
        _onSettingsChanged();
    }
}
