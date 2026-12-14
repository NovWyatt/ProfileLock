namespace ProfileLock.Core;

public static class Constants
{
    public const string LegacyNativeHostName = "com.wyatt.profilelock";
    public const string TrayMutexName = "Local\\WyattProfileLockApp";
    public const string StateFileMutexName = "Local\\WyattProfileLockStateFile";
    public const string RunRegistryValueName = "ProfileLock";
    public const string LegacyRunRegistryValueName = "ProfileLockTray";

    public static string GetAppDataDirectory()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "ProfileLock");
    }

    public static string GetStateFilePath() => Path.Combine(GetAppDataDirectory(), "state.json");
}

public sealed class BrowserProfileInfo
{
    public string Directory { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
}

public sealed class AuditLogEntry
{
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ProfileTag { get; set; } = string.Empty;
    public string Event { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}

public sealed class ProtectedProfileRecord
{
    public string ProfileTag { get; set; } = string.Empty;
    public string ProfileLabel { get; set; } = "Profile cá nhân";
    public string BrowserName { get; set; } = string.Empty;
    public string BrowserExePath { get; set; } = string.Empty;
    public string UserDataDir { get; set; } = string.Empty;
    public string? ProfileDirectory { get; set; }
    public string? WindowAumid { get; set; }

    public bool IsLocked { get; set; }
    public DateTimeOffset? LockedAtUtc { get; set; }

    public string? PasswordSalt { get; set; }
    public int PasswordIterations { get; set; } = 600_000;
    public string? PasswordHash { get; set; }

    public int FailedAttempts { get; set; }
    public DateTimeOffset? CooldownUntilUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool HasVerifier =>
        !string.IsNullOrWhiteSpace(PasswordSalt) &&
        !string.IsNullOrWhiteSpace(PasswordHash) &&
        PasswordIterations >= 100_000;
}

public sealed class CompanionState
{
    public bool WatchdogEnabled { get; set; } = true;
    public bool AutoLockOnWindowsLock { get; set; } = true;
    public bool GlobalHotkeyEnabled { get; set; } = true;
    public bool IdleLockEnabled { get; set; } = false;
    public int IdleLockMinutes { get; set; } = 10;
    public Dictionary<string, ProtectedProfileRecord> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<AuditLogEntry> AuditLog { get; set; } = new();
}
