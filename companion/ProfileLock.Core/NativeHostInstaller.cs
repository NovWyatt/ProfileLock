using Microsoft.Win32;

namespace ProfileLock.Core;

public static class NativeHostInstaller
{
    private static readonly string[] LegacyNativeHostKeys =
    {
        @"Software\Google\Chrome\NativeMessagingHosts\" + Constants.LegacyNativeHostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + Constants.LegacyNativeHostName,
        @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\" + Constants.LegacyNativeHostName,
        @"Software\Chromium\NativeMessagingHosts\" + Constants.LegacyNativeHostName
    };

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void CleanupLegacyNativeMessagingHost()
    {
        foreach (string subKey in LegacyNativeHostKeys)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            }
            catch
            {
                // Ignore if already absent.
            }
        }

        string legacyManifest = Path.Combine(Constants.GetAppDataDirectory(), $"{Constants.LegacyNativeHostName}.json");
        if (File.Exists(legacyManifest))
        {
            try { File.Delete(legacyManifest); } catch { }
        }
    }

    public static bool IsAutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        var val = key?.GetValue(Constants.RunRegistryValueName) as string;
        return !string.IsNullOrWhiteSpace(val);
    }

    public static void SetAutoStart(bool enable, string? appExePath = null)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        key.DeleteValue(Constants.LegacyRunRegistryValueName, throwOnMissingValue: false);

        if (enable)
        {
            if (string.IsNullOrWhiteSpace(appExePath) || !File.Exists(appExePath))
            {
                throw new FileNotFoundException("Không tìm thấy ProfileLock.exe để cài khởi động cùng Windows.", appExePath);
            }
            key.SetValue(Constants.RunRegistryValueName, $"\"{Path.GetFullPath(appExePath)}\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(Constants.RunRegistryValueName, throwOnMissingValue: false);
        }
    }
}
