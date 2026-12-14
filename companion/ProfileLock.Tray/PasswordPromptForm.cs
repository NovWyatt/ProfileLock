using ProfileLock.Core;

namespace ProfileLock.Tray;

public sealed class PasswordPromptForm : Form
{
    private readonly TextBox _passwordBox;
    private readonly Label _errorLabel;
    private readonly IReadOnlyList<ProtectedProfileRecord> _lockedProfiles;

    public PasswordPromptForm(string title, string promptText, IReadOnlyList<ProtectedProfileRecord> lockedProfiles)
    {
        _lockedProfiles = lockedProfiles;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        ClientSize = new Size(400, 175);
        BackColor = Color.FromArgb(15, 23, 42);
        ForeColor = Color.FromArgb(241, 245, 249);
        Font = new Font("Segoe UI", 9.5f);

        var prompt = new Label
        {
            Text = promptText,
            Location = new Point(16, 14),
            Size = new Size(368, 42),
            ForeColor = Color.FromArgb(203, 213, 225)
        };

        _passwordBox = new TextBox
        {
            Location = new Point(16, 64),
            Size = new Size(368, 28),
            UseSystemPasswordChar = true,
            BackColor = Color.FromArgb(2, 6, 23),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _errorLabel = new Label
        {
            Location = new Point(16, 98),
            Size = new Size(368, 22),
            ForeColor = Color.FromArgb(248, 113, 113),
            Text = string.Empty
        };

        var okBtn = new Button
        {
            Text = "Xác nhận",
            Location = new Point(204, 128),
            Size = new Size(88, 32),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        okBtn.FlatAppearance.BorderSize = 0;
        okBtn.Click += (_, _) => ValidateAndClose();

        var cancelBtn = new Button
        {
            Text = "Hủy",
            Location = new Point(300, 128),
            Size = new Size(84, 32),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            DialogResult = DialogResult.Cancel
        };
        cancelBtn.FlatAppearance.BorderSize = 0;

        Controls.AddRange(new Control[] { prompt, _passwordBox, _errorLabel, okBtn, cancelBtn });
        AcceptButton = okBtn;
        CancelButton = cancelBtn;
    }

    private void ValidateAndClose()
    {
        string entered = _passwordBox.Text;
        if (string.IsNullOrEmpty(entered))
        {
            _errorLabel.Text = "Vui lòng nhập mật khẩu.";
            return;
        }

        // Accept if password matches any currently locked profile that has a synced verifier.
        bool matched = _lockedProfiles.Any(p =>
            p.HasVerifier &&
            PasswordVerifier.Verify(entered, p.PasswordSalt, p.PasswordIterations, p.PasswordHash));

        if (!matched)
        {
            _errorLabel.Text = "Mật khẩu không đúng.";
            _passwordBox.Clear();
            _passwordBox.Focus();
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    public static bool PromptIfLocked(StateStore store, string actionDescription)
    {
        var state = store.Load();
        var lockedWithVerifier = state.Profiles.Values
            .Where(p => p.IsLocked && p.HasVerifier)
            .ToList();

        if (lockedWithVerifier.Count == 0)
        {
            return true;
        }

        using var dlg = new PasswordPromptForm(
            "ProfileLock — Yêu cầu mật khẩu",
            $"Hiện có {lockedWithVerifier.Count} profile đang bị khóa. Nhập mật khẩu bảo mật để {actionDescription}:",
            lockedWithVerifier);

        return dlg.ShowDialog() == DialogResult.OK;
    }
}
