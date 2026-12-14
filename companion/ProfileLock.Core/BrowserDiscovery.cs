using System.Diagnostics;
using System.Text.Json;

namespace ProfileLock.Core;

public sealed class DetectedBrowser
{
    public string Name { get; init; } = string.Empty;
    public string ExePath { get; init; } = string.Empty;
    public string UserDataDir { get; init; } = string.Empty;
}

public static class BrowserDiscovery
{
    private sealed record BrowserSpec(string Name, string ExeFileName, string RelativeUserDataPath, string[] CandidateExePaths);

    private static readonly BrowserSpec[] KnownBrowsers =
    {
        new(
            "Google Chrome",
            "chrome.exe",
            Path.Combine("Google", "Chrome", "User Data"),
            new[]
            {
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
            }),
        new(
            "Microsoft Edge",
            "msedge.exe",
            Path.Combine("Microsoft", "Edge", "User Data"),
            new[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            }),
        new(
            "Brave",
            "brave.exe",
            Path.Combine("BraveSoftware", "Brave-Browser", "User Data"),
            new[]
            {
                @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
                @"C:\Program Files (x86)\BraveSoftware\Brave-Browser\Application\brave.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"BraveSoftware\Brave-Browser\Application\brave.exe")
            }),
        new(
            "Vivaldi",
            "vivaldi.exe",
            Path.Combine("Vivaldi", "User Data"),
            new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Vivaldi\Application\vivaldi.exe"),
                @"C:\Program Files\Vivaldi\Application\vivaldi.exe"
            })
    };

    public static DetectedBrowser? DetectParentBrowser()
    {
        int currentPid = Environment.ProcessId;
        var visited = new HashSet<int> { currentPid };

        // Walk up to 6 ancestors to locate the spawning Chromium browser executable.
        for (int depth = 0; depth < 6; depth++)
        {
            int? parentPid = WindowInterop.GetParentProcessId(currentPid);
            if (parentPid is null || parentPid <= 0 || !visited.Add(parentPid.Value))
            {
                break;
            }

            string? exePath = WindowInterop.GetProcessImagePath(parentPid.Value);
            if (!string.IsNullOrWhiteSpace(exePath) && WindowInterop.IsChromiumExecutable(exePath))
            {
                return FromExecutablePath(exePath);
            }

            currentPid = parentPid.Value;
        }

        return null;
    }

    public static DetectedBrowser FromExecutablePath(string exePath)
    {
        string fileName = Path.GetFileName(exePath);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var spec in KnownBrowsers)
        {
            if (string.Equals(spec.ExeFileName, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return new DetectedBrowser
                {
                    Name = spec.Name,
                    ExePath = exePath,
                    UserDataDir = Path.Combine(localAppData, spec.RelativeUserDataPath)
                };
            }
        }

        return new DetectedBrowser
        {
            Name = Path.GetFileNameWithoutExtension(exePath),
            ExePath = exePath,
            UserDataDir = string.Empty
        };
    }

    public static List<DetectedBrowser> FindInstalledBrowsers()
    {
        var results = new List<DetectedBrowser>();
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var spec in KnownBrowsers)
        {
            string? foundExe = spec.CandidateExePaths.FirstOrDefault(File.Exists);
            if (foundExe is not null)
            {
                results.Add(new DetectedBrowser
                {
                    Name = spec.Name,
                    ExePath = foundExe,
                    UserDataDir = Path.Combine(localAppData, spec.RelativeUserDataPath)
                });
            }
        }

        return results;
    }

    public static List<BrowserProfileInfo> ReadBrowserProfiles(string? userDataDir, string? excludeDirectory = null)
    {
        var profiles = new List<BrowserProfileInfo>();
        if (string.IsNullOrWhiteSpace(userDataDir))
        {
            return profiles;
        }

        string localStatePath = Path.Combine(userDataDir, "Local State");
        if (!File.Exists(localStatePath))
        {
            return profiles;
        }

        try
        {
            using var stream = new FileStream(localStatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);

            if (!doc.RootElement.TryGetProperty("profile", out var profileObj) ||
                !profileObj.TryGetProperty("info_cache", out var infoCache) ||
                infoCache.ValueKind != JsonValueKind.Object)
            {
                return profiles;
            }

            foreach (var prop in infoCache.EnumerateObject())
            {
                string dirName = prop.Name;
                if (string.Equals(dirName, "Guest Profile", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(dirName, "System Profile", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(excludeDirectory) &&
                    string.Equals(dirName, excludeDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string displayName = dirName;
                string userName = string.Empty;

                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    if (prop.Value.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        string? raw = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(raw)) displayName = raw;
                    }
                    if (prop.Value.TryGetProperty("user_name", out var userEl) && userEl.ValueKind == JsonValueKind.String)
                    {
                        userName = userEl.GetString() ?? string.Empty;
                    }
                }

                profiles.Add(new BrowserProfileInfo
                {
                    Directory = dirName,
                    DisplayName = displayName,
                    UserName = userName
                });
            }
        }
        catch
        {
            // Return whatever was parsed safely; never crash on browser write races.
        }

        profiles.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase));
        return profiles;
    }

    public static string? InferProfileDirectoryFromAumid(string? aumid, string? userDataDir)
    {
        if (string.IsNullOrWhiteSpace(aumid) || string.IsNullOrWhiteSpace(userDataDir))
        {
            return null;
        }

        var allProfiles = ReadBrowserProfiles(userDataDir, excludeDirectory: null);
        if (allProfiles.Count == 0)
        {
            return null;
        }

        // Chromium appends ".Profile N" (or ".<Directory>") to the base AppUserModelID for non-Default profiles.
        foreach (var prof in allProfiles)
        {
            if (string.Equals(prof.Directory, "Default", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalizedSuffix = "." + prof.Directory.Replace(" ", "");
            if (aumid.EndsWith("." + prof.Directory, StringComparison.OrdinalIgnoreCase) ||
                aumid.EndsWith(normalizedSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return prof.Directory;
            }
        }

        // If no non-Default suffix matched and Default exists in Local State, it's Default (unless Guest).
        if (!aumid.Contains("Guest", StringComparison.OrdinalIgnoreCase) &&
            allProfiles.Any(p => string.Equals(p.Directory, "Default", StringComparison.OrdinalIgnoreCase)))
        {
            return "Default";
        }

        return null;
    }

    public static (bool Ok, string? Error) LaunchGuestMode(string? browserExePath)
    {
        if (string.IsNullOrWhiteSpace(browserExePath) || !File.Exists(browserExePath))
        {
            return (false, "Không tìm thấy tệp thực thi trình duyệt.");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = browserExePath,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("--guest");
            Process.Start(psi);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Không mở được chế độ Khách: {ex.Message}");
        }
    }

    public static bool IsSafeProfileDirectoryName(string? profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory) || profileDirectory.Length > 120)
        {
            return false;
        }
        if (profileDirectory.StartsWith('-') || profileDirectory.Contains(".."))
        {
            return false;
        }
        foreach (char c in profileDirectory)
        {
            if (c == '\\' || c == '/' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
            {
                return false;
            }
            if (char.IsControl(c))
            {
                return false;
            }
        }
        return true;
    }

    public static (bool Ok, string? Error) LaunchProfile(string? browserExePath, string profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(browserExePath) || !File.Exists(browserExePath))
        {
            return (false, "Không tìm thấy tệp thực thi trình duyệt.");
        }
        if (!IsSafeProfileDirectoryName(profileDirectory))
        {
            return (false, "Tên thư mục profile không hợp lệ.");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = browserExePath,
                UseShellExecute = false
            };
            psi.ArgumentList.Add($"--profile-directory={profileDirectory}");
            Process.Start(psi);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Không mở được profile '{profileDirectory}': {ex.Message}");
        }
    }
}
