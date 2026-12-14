using ProfileLock.Core;

namespace ProfileLock.Tray;

public sealed class UnlockGateForm : Form
{
    private readonly StateStore _store;
    private readonly WatchdogService _watchdog;
    private readonly string _profileTag;
    private readonly Action _onUnlocked;

    private readonly Label _subtitleLabel;
    private readonly TextBox _passwordBox;
    private readonly Button _toggleVisBtn;
    private readonly Button _unlockBtn;
    private readonly Label _errorLabel;
    private readonly FlowLayoutPanel _otherProfilesPanel;
    private readonly System.Windows.Forms.Timer _cooldownTimer;

    private ProtectedProfileRecord _profile;

    public UnlockGateForm(StateStore store, WatchdogService watchdog, ProtectedProfileRecord profile, Action onUnlocked)
    {
        _store = store;
        _watchdog = watchdog;
        _profileTag = profile.ProfileTag;
        _profile = profile;
        _onUnlocked = onUnlocked;

        Text = "ProfileLock — Profile trình duyệt đang được khóa";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        ClientSize = new Size(470, 440);
        BackColor = Color.FromArgb(15, 23, 42);
        ForeColor = Color.FromArgb(248, 250, 252);
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label
        {
            Text = "Profile đang được bảo vệ",
            Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            Location = new Point(24, 20),
            Size = new Size(422, 32),
            TextAlign = ContentAlignment.MiddleCenter
        };

        _subtitleLabel = new Label
        {
            Text = $"{profile.ProfileLabel} ({(string.IsNullOrWhiteSpace(profile.BrowserName) ? "Trình duyệt" : profile.BrowserName)}) đã được khóa.\nNhập mật khẩu để mở lại, hoặc dùng chế độ Khách / chuyển sang profile khác.",
            ForeColor = Color.FromArgb(148, 163, 184),
            Location = new Point(24, 58),
            Size = new Size(422, 44),
            TextAlign = ContentAlignment.TopCenter
        };

        _passwordBox = new TextBox
        {
            Location = new Point(24, 114),
            Size = new Size(354, 30),
            UseSystemPasswordChar = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 10.5f)
        };

        _toggleVisBtn = new Button
        {
            Text = "Hiện",
            Location = new Point(386, 114),
            Size = new Size(60, 29),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _toggleVisBtn.FlatAppearance.BorderSize = 0;
        _toggleVisBtn.Click += (_, _) =>
        {
            _passwordBox.UseSystemPasswordChar = !_passwordBox.UseSystemPasswordChar;
            _toggleVisBtn.Text = _passwordBox.UseSystemPasswordChar ? "Hiện" : "Ẩn";
            _passwordBox.Focus();
        };

        _unlockBtn = new Button
        {
            Text = "Mở khóa & Mở lại Profile",
            Location = new Point(24, 154),
            Size = new Size(422, 38),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat
        };
        _unlockBtn.FlatAppearance.BorderSize = 0;
        _unlockBtn.Click += (_, _) => AttemptUnlock();

        _errorLabel = new Label
        {
            Location = new Point(24, 198),
            Size = new Size(422, 24),
            ForeColor = Color.FromArgb(248, 113, 113),
            TextAlign = ContentAlignment.MiddleCenter
        };

        var sep = new Label
        {
            Text = "────── Dành cho người dùng khác ──────",
            Location = new Point(24, 228),
            Size = new Size(422, 20),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextAlign = ContentAlignment.MiddleCenter
        };

        var guestBtn = new Button
        {
            Text = "Mở chế độ Khách (Guest Mode)",
            Location = new Point(24, 256),
            Size = new Size(422, 36),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat
        };
        guestBtn.FlatAppearance.BorderSize = 0;
        guestBtn.Click += (_, _) => OpenGuestAndClose();

        var otherLbl = new Label
        {
            Text = "Hoặc chuyển sang một Profile trình duyệt khác:",
            Location = new Point(24, 300),
            Size = new Size(422, 20),
            ForeColor = Color.FromArgb(148, 163, 184)
        };

        _otherProfilesPanel = new FlowLayoutPanel
        {
            Location = new Point(24, 322),
            Size = new Size(422, 72),
            AutoScroll = true,
            BackColor = Color.FromArgb(2, 6, 23),
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(4)
        };

        var closeBtn = new Button
        {
            Text = "Đóng (giữ trạng thái khóa)",
            Location = new Point(266, 402),
            Size = new Size(180, 28),
            BackColor = Color.FromArgb(30, 41, 59),
            ForeColor = Color.FromArgb(203, 213, 225),
            FlatStyle = FlatStyle.Flat
        };
        closeBtn.FlatAppearance.BorderSize = 0;
        closeBtn.Click += (_, _) => Close();

        Controls.AddRange(new Control[]
        {
            title, _subtitleLabel, _passwordBox, _toggleVisBtn, _unlockBtn,
            _errorLabel, sep, guestBtn, otherLbl, _otherProfilesPanel, closeBtn
        });

        AcceptButton = _unlockBtn;
        CancelButton = closeBtn;

        _cooldownTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _cooldownTimer.Tick += (_, _) => UpdateCooldownUi();
        _cooldownTimer.Start();

        PopulateOtherProfiles();
        UpdateCooldownUi();
    }

    private void PopulateOtherProfiles()
    {
        _otherProfilesPanel.Controls.Clear();
        var others = BrowserDiscovery.ReadBrowserProfiles(_profile.UserDataDir, excludeDirectory: _profile.ProfileDirectory);

        if (others.Count == 0)
        {
            _otherProfilesPanel.Controls.Add(new Label
            {
                Text = "Không tìm thấy profile khác trong trình duyệt này. Hãy bấm nút Mở chế độ Khách ở trên.",
                ForeColor = Color.FromArgb(148, 163, 184),
                Size = new Size(396, 48),
                Padding = new Padding(4)
            });
            return;
        }

        foreach (var prof in others)
        {
            var captured = prof;
            var btn = new Button
            {
                Text = $"{captured.DisplayName} ({captured.Directory})",
                Width = 394,
                Height = 30,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(2)
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            btn.Click += (_, _) =>
            {
                var (ok, err) = BrowserDiscovery.LaunchProfile(ResolveBrowserExe(), captured.Directory);
                if (ok)
                {
                    Close();
                }
                else
                {
                    _errorLabel.Text = err ?? "Không mở được profile đã chọn.";
                }
            };
            _otherProfilesPanel.Controls.Add(btn);
        }
    }

    private string? ResolveBrowserExe()
    {
        if (File.Exists(_profile.BrowserExePath))
        {
            return _profile.BrowserExePath;
        }
        return BrowserDiscovery.FindInstalledBrowsers().FirstOrDefault()?.ExePath;
    }

    private void OpenGuestAndClose()
    {
        var (ok, err) = BrowserDiscovery.LaunchGuestMode(ResolveBrowserExe());
        if (ok)
        {
            Close();
        }
        else
        {
            _errorLabel.Text = err ?? "Không mở được chế độ Khách.";
        }
    }

    private void UpdateCooldownUi()
    {
        var state = _store.Load();
        if (!state.Profiles.TryGetValue(_profileTag, out var latest))
        {
            return;
        }
        _profile = latest;

        if (!_profile.IsLocked)
        {
            Close();
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (_profile.CooldownUntilUtc is not null && _profile.CooldownUntilUtc > now)
        {
            int waitSec = (int)Math.Ceiling((_profile.CooldownUntilUtc.Value - now).TotalSeconds);
            _unlockBtn.Enabled = false;
            _passwordBox.Enabled = false;
            _errorLabel.Text = $"Nhập sai nhiều lần. Vui lòng thử lại sau {waitSec} giây…";
        }
        else if (!_unlockBtn.Enabled)
        {
            _unlockBtn.Enabled = true;
            _passwordBox.Enabled = true;
            _errorLabel.Text = string.Empty;
            _passwordBox.Focus();
        }
    }

    private void AttemptUnlock()
    {
        string pw = _passwordBox.Text;
        if (string.IsNullOrEmpty(pw))
        {
            _errorLabel.Text = "Vui lòng nhập mật khẩu.";
            return;
        }

        _unlockBtn.Enabled = false;
        _errorLabel.Text = string.Empty;
        Application.DoEvents();

        var (ok, error) = _store.Update<(bool Ok, string? Error)>(state =>
        {
            if (!state.Profiles.TryGetValue(_profileTag, out var rec))
            {
                return (false, "Không tìm thấy hồ sơ profile.");
            }

            var now = DateTimeOffset.UtcNow;
            if (rec.CooldownUntilUtc is not null && rec.CooldownUntilUtc > now)
            {
                int waitSec = (int)Math.Ceiling((rec.CooldownUntilUtc.Value - now).TotalSeconds);
                return (false, $"Tạm khóa nhập liệu ({waitSec}s).");
            }

            if (!rec.HasVerifier)
            {
                rec.IsLocked = false;
                rec.LockedAtUtc = null;
                return (true, null);
            }

            if (!PasswordVerifier.Verify(pw, rec.PasswordSalt, rec.PasswordIterations, rec.PasswordHash))
            {
                rec.FailedAttempts += 1;
                var cooldown = PasswordVerifier.ComputeCooldown(rec.FailedAttempts);
                rec.CooldownUntilUtc = cooldown > TimeSpan.Zero ? now + cooldown : null;
                StateStore.AppendAudit(state, _profileTag, "failed_password", $"Nhập sai mật khẩu (lần {rec.FailedAttempts})");
                string msg = cooldown > TimeSpan.Zero
                    ? $"Mật khẩu không đúng. Tạm khóa {(int)cooldown.TotalSeconds} giây."
                    : "Mật khẩu không đúng.";
                return (false, msg);
            }

            rec.IsLocked = false;
            rec.LockedAtUtc = null;
            rec.FailedAttempts = 0;
            rec.CooldownUntilUtc = null;
            StateStore.AppendAudit(state, _profileTag, "unlock", $"Mở khóa thành công profile '{rec.ProfileLabel}'");
            return (true, null);
        });

        if (!ok)
        {
            _passwordBox.Clear();
            _unlockBtn.Enabled = true;
            _errorLabel.Text = error ?? "Mật khẩu không đúng.";
            UpdateCooldownUi();
            _passwordBox.Focus();
            return;
        }

        string? exe = ResolveBrowserExe();
        // Cancel any pending process cleanup before launching the unlocked profile.
        _watchdog.ClearPendingForBrowser(exe);
        _onUnlocked();

        if (!string.IsNullOrWhiteSpace(exe))
        {
            string targetDir = string.IsNullOrWhiteSpace(_profile.ProfileDirectory) ? "Default" : _profile.ProfileDirectory;
            _ = BrowserDiscovery.LaunchProfile(exe, targetDir);
        }

        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cooldownTimer.Stop();
            _cooldownTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
