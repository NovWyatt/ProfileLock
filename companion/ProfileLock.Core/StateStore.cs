using System.Text.Json;

namespace ProfileLock.Core;

public sealed class StateStore
{
    private const int MaxAuditEntries = 100;
    private readonly string _filePath;
    private readonly string _mutexName;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public StateStore(string? customFilePath = null, string? customMutexName = null)
    {
        _filePath = customFilePath ?? Constants.GetStateFilePath();
        _mutexName = customMutexName ?? Constants.StateFileMutexName;
    }

    public CompanionState Load()
    {
        return ExecuteUnderLock(() => ReadUnsafe());
    }

    public T Update<T>(Func<CompanionState, T> mutator)
    {
        return ExecuteUnderLock(() =>
        {
            var state = ReadUnsafe();
            T result = mutator(state);
            WriteUnsafe(state);
            return result;
        });
    }

    public void Update(Action<CompanionState> mutator)
    {
        Update(state =>
        {
            mutator(state);
            return true;
        });
    }

    public static void AppendAudit(CompanionState state, string profileTag, string eventName, string detail)
    {
        state.AuditLog.Insert(0, new AuditLogEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            ProfileTag = profileTag,
            Event = eventName,
            Detail = detail
        });
        if (state.AuditLog.Count > MaxAuditEntries)
        {
            state.AuditLog.RemoveRange(MaxAuditEntries, state.AuditLog.Count - MaxAuditEntries);
        }
    }

    private T ExecuteUnderLock<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, _mutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                throw new TimeoutException("Timed out acquiring ProfileLock state lock.");
            }

            return action();
        }
        finally
        {
            if (acquired)
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
        }
    }

    private CompanionState ReadUnsafe()
    {
        if (!File.Exists(_filePath))
        {
            return new CompanionState();
        }

        try
        {
            string json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<CompanionState>(json, JsonOptions);
            if (parsed is null)
            {
                return new CompanionState();
            }
            parsed.Profiles = parsed.Profiles is null
                ? new Dictionary<string, ProtectedProfileRecord>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, ProtectedProfileRecord>(parsed.Profiles, StringComparer.OrdinalIgnoreCase);
            parsed.AuditLog ??= new List<AuditLogEntry>();
            return parsed;
        }
        catch
        {
            return new CompanionState();
        }
    }

    private void WriteUnsafe(CompanionState state)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{_filePath}.{Environment.ProcessId}.tmp";
        string json = JsonSerializer.Serialize(state, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }
}
