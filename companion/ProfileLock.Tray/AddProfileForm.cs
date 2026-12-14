using System.Security.Cryptography;
using ProfileLock.Core;

namespace ProfileLock.Tray;

public sealed class AddProfileForm : Form
{
    private sealed class CandidateWindowItem
    {
        public string BrowserName { get; init; } = string.Empty;
        public string BrowserExePath { get; init; } = string.Empty;
        public string UserDataDir { get; init; } = string.Empty;
        public string? ProfileDirectory { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Aumid { get; init; } = string.Empty;
    }

    private readonly StateStore _store;
    private readonly ListView _candidatesList;
    private readonly TextBox _labelBox;
    private readonly TextBox _pwBox;
    private readonly TextBox _pwConfirmBox;
    private readonly Label _infoLabel;
    private readonly Button _saveBtn;

    public AddProfileForm(StateStore store)
    {
        _store = store;

        Text = "ProfileLock — Chọn Profile trình duyệt cần bảo vệ";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(640, 455);
        BackColor = Color.FromArgb(15, 23, 42);
        ForeColor = Color.FromArgb(241, 245, 249);
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label
        {
            Text = "Chọn cửa sổ Profile trình duyệt đang mở cần khóa bằng mật khẩu:",
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Location = new Point(16, 14),
            AutoSize = true
        };

        var hint = new Label
        {
            Text = "Mở sẵn Brave / Chrome / Edge tại đúng profile của bạn, rồi bấm Làm mới nếu chưa thấy.",
            ForeColor = Color.FromArgb(148, 163, 184),
            Location = new Point(16, 38),
            Size = new Size(500, 22)
        };

        var refreshBtn = new Button
        {
            Text = "Làm mới",
            Location = new Point(536, 32),
            Size = new Size(88, 28),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        refreshBtn.FlatAppearance.BorderSize = 0;
        refreshBtn.Click += (_, _) => ScanOpenBrowsers();

        _candidatesList = new ListView
        {
            Location = new Point(16, 68),
            Size = new Size(608, 155),
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            GridLines = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White
        };
        _candidatesList.Columns.Add("Trình duyệt", 110);
        _candidatesList.Columns.Add("Profile", 145);
        _candidatesList.Columns.Add("Thư mục", 85);
        _candidatesList.Columns.Add("AppUserModelID (Windows)", 250);
        _candidatesList.SelectedIndexChanged += (_, _) => OnSelectionChanged();

        var lblLabel = new Label { Text = "Tên hiển thị:", Location = new Point(16, 238), Size = new Size(135, 24) };
        _labelBox = new TextBox
        {
            Location = new Point(156, 235),
            Size = new Size(468, 26),
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        var lblPw = new Label { Text = "Mật khẩu bảo vệ:", Location = new Point(16, 274), Size = new Size(135, 24) };
        _pwBox = new TextBox
        {
            Location = new Point(156, 271),
            Size = new Size(468, 26),
            UseSystemPasswordChar = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        var lblPw2 = new Label { Text = "Nhập lại mật khẩu:", Location = new Point(16, 310), Size = new Size(135, 24) };
        _pwConfirmBox = new TextBox
        {
            Location = new Point(156, 307),
            Size = new Size(468, 26),
            UseSystemPasswordChar = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _infoLabel = new Label
        {
            Location = new Point(16, 348),
            Size = new Size(608, 44),
            ForeColor = Color.FromArgb(251, 191, 36)
        };

        _saveBtn = new Button
        {
            Text = "Kích hoạt bảo vệ Profile",
            Location = new Point(352, 404),
            Size = new Size(180, 34),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _saveBtn.FlatAppearance.BorderSize = 0;
        _saveBtn.Click += (_, _) => SaveSelectedProfile();

        var cancelBtn = new Button
        {
            Text = "Hủy",
            Location = new Point(540, 404),
            Size = new Size(84, 34),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            DialogResult = DialogResult.Cancel
        };
        cancelBtn.FlatAppearance.BorderSize = 0;

        Controls.AddRange(new Control[]
        {
            title, hint, refreshBtn, _candidatesList,
            lblLabel, _labelBox, lblPw, _pwBox, lblPw2, _pwConfirmBox,
            _infoLabel, _saveBtn, cancelBtn
        });
        AcceptButton = _saveBtn;
        CancelButton = cancelBtn;

        ScanOpenBrowsers();
    }

    private void ScanOpenBrowsers()
    {
        _candidatesList.Items.Clear();

        var seenAumids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var openWindows = WindowInterop.EnumerateBrowserWindows(includeHidden: false);

        foreach (var win in openWindows)
        {
            if (!WindowInterop.IsProtectedAumidEligible(win.Aumid))
            {
                continue;
            }
            if (!seenAumids.Add(win.Aumid!))
            {
                continue;
            }

            var browser = BrowserDiscovery.FromExecutablePath(win.ProcessPath);
            string? inferredDir = BrowserDiscovery.InferProfileDirectoryFromAumid(win.Aumid, browser.UserDataDir);
            var knownProfiles = BrowserDiscovery.ReadBrowserProfiles(browser.UserDataDir, excludeDirectory: null);
            var matchedProf = knownProfiles.FirstOrDefault(p =>
                string.Equals(p.Directory, inferredDir, StringComparison.OrdinalIgnoreCase));

            string displayName = matchedProf?.DisplayName
                ?? (!string.IsNullOrWhiteSpace(inferredDir) ? inferredDir : browser.Name);

            var item = new CandidateWindowItem
            {
                BrowserName = browser.Name,
                BrowserExePath = browser.ExePath,
                UserDataDir = browser.UserDataDir,
                ProfileDirectory = inferredDir ?? "Default",
                DisplayName = displayName,
                Aumid = win.Aumid!
            };

            var lvi = new ListViewItem(item.BrowserName);
            lvi.SubItems.Add(item.DisplayName);
            lvi.SubItems.Add(item.ProfileDirectory ?? "Default");
            lvi.SubItems.Add(item.Aumid);
            lvi.Tag = item;
            _candidatesList.Items.Add(lvi);
        }

        if (_candidatesList.Items.Count > 0)
        {
            _candidatesList.Items[0].Selected = true;
            _infoLabel.ForeColor = Color.FromArgb(110, 231, 183);
            _infoLabel.Text = $"Tìm thấy {_candidatesList.Items.Count} profile trình duyệt đang mở. Chọn đúng profile của bạn và đặt mật khẩu.";
        }
        else
        {
            _infoLabel.ForeColor = Color.FromArgb(251, 191, 36);
            _infoLabel.Text = "Chưa thấy cửa sổ Brave / Chrome / Edge nào đang mở. Hãy mở trình duyệt tại profile cần bảo vệ rồi bấm 'Làm mới'.";
        }
    }

    private void OnSelectionChanged()
    {
        if (_candidatesList.SelectedItems.Count == 0) return;
        if (_candidatesList.SelectedItems[0].Tag is CandidateWindowItem item)
        {
            _labelBox.Text = $"{item.BrowserName} — {item.DisplayName}";
        }
    }

    private void SaveSelectedProfile()
    {
        if (_candidatesList.SelectedItems.Count == 0 ||
            _candidatesList.SelectedItems[0].Tag is not CandidateWindowItem chosen)
        {
            _infoLabel.ForeColor = Color.FromArgb(248, 113, 113);
            _infoLabel.Text = "Vui lòng chọn một profile trình duyệt trong danh sách.";
            return;
        }

        string pw = _pwBox.Text;
        string pw2 = _pwConfirmBox.Text;
        if (pw.Length < 4)
        {
            _infoLabel.ForeColor = Color.FromArgb(248, 113, 113);
            _infoLabel.Text = "Mật khẩu phải có ít nhất 4 ký tự.";
            return;
        }
        if (pw != pw2)
        {
            _infoLabel.ForeColor = Color.FromArgb(248, 113, 113);
            _infoLabel.Text = "Mật khẩu nhập lại không khớp.";
            return;
        }

        _saveBtn.Enabled = false;
        _infoLabel.ForeColor = Color.FromArgb(147, 197, 253);
        _infoLabel.Text = "Đang tạo mã băm PBKDF2-SHA256 (600.000 vòng)…";
        Application.DoEvents();

        try
        {
            var (salt, iters, hash) = PasswordVerifier.CreateVerifier(pw);
            string label = string.IsNullOrWhiteSpace(_labelBox.Text)
                ? $"{chosen.BrowserName} — {chosen.DisplayName}"
                : _labelBox.Text.Trim();

            _store.Update(state =>
            {
                var existing = state.Profiles.Values.FirstOrDefault(p =>
                    string.Equals(p.WindowAumid, chosen.Aumid, StringComparison.OrdinalIgnoreCase));

                string tag = existing?.ProfileTag ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
                var rec = existing ?? new ProtectedProfileRecord { ProfileTag = tag };
                rec.ProfileLabel = label;
                rec.BrowserName = chosen.BrowserName;
                rec.BrowserExePath = chosen.BrowserExePath;
                rec.UserDataDir = chosen.UserDataDir;
                rec.ProfileDirectory = chosen.ProfileDirectory;
                rec.WindowAumid = chosen.Aumid;
                rec.PasswordSalt = salt;
                rec.PasswordIterations = iters;
                rec.PasswordHash = hash;
                rec.IsLocked = false;
                rec.LockedAtUtc = null;
                rec.FailedAttempts = 0;
                rec.CooldownUntilUtc = null;
                rec.LastSeenUtc = DateTimeOffset.UtcNow;

                state.Profiles[tag] = rec;
                state.WatchdogEnabled = true;
                StateStore.AppendAudit(state, tag, "setup_profile", $"Bảo vệ profile '{label}' ({chosen.Aumid})");
            });

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _saveBtn.Enabled = true;
            _infoLabel.ForeColor = Color.FromArgb(248, 113, 113);
            _infoLabel.Text = $"Lỗi lưu cấu hình: {ex.Message}";
        }
    }
}
