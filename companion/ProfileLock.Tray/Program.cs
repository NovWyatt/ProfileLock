using ProfileLock.Core;

namespace ProfileLock.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--cleanup-legacy", StringComparison.OrdinalIgnoreCase))
        {
            NativeHostInstaller.CleanupLegacyNativeMessagingHost();
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "--uninstall", StringComparison.OrdinalIgnoreCase))
        {
            NativeHostInstaller.CleanupLegacyNativeMessagingHost();
            NativeHostInstaller.SetAutoStart(false);
            return;
        }

        using var singleInstance = new Mutex(true, Constants.TrayMutexName, out bool createdNew);
        if (!createdNew)
        {
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext());
    }
}
