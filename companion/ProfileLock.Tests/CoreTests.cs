using ProfileLock.Core;
using Xunit;

namespace ProfileLock.Tests;

public sealed class PasswordVerifierTests
{
    [Fact]
    public void CreateAndVerify_RoundTripSucceeds()
    {
        var (salt, iterations, hash) = PasswordVerifier.CreateVerifier("S3cret!Pass", 100_000);

        Assert.Equal(100_000, iterations);
        Assert.True(PasswordVerifier.Verify("S3cret!Pass", salt, iterations, hash));
        Assert.False(PasswordVerifier.Verify("WrongPass", salt, iterations, hash));
    }

    [Fact]
    public void CreateVerifier_EmptyPasswordThrows()
    {
        Assert.Throws<ArgumentException>(() => PasswordVerifier.CreateVerifier(""));
    }

    [Theory]
    [InlineData("", "c2FsdHNhbHRzYWx0", 100_000, "aGFzaA==")]
    [InlineData("pass", null, 100_000, "aGFzaA==")]
    [InlineData("pass", "not-base64!!!", 100_000, "aGFzaA==")]
    [InlineData("pass", "c2FsdHNhbHRzYWx0", 50_000, "aGFzaA==")]
    [InlineData("pass", "c2FsdHNhbHRzYWx0", 6_000_000, "aGFzaA==")]
    public void Verify_RejectsInvalidInputs(string password, string? salt, int iterations, string? hash)
    {
        Assert.False(PasswordVerifier.Verify(password, salt, iterations, hash));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 5)]
    [InlineData(4, 15)]
    [InlineData(5, 30)]
    [InlineData(6, 60)]
    [InlineData(7, 60)]
    [InlineData(8, 300)]
    public void ComputeCooldown_MatchesProgressiveSchedule(int attempts, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PasswordVerifier.ComputeCooldown(attempts));
    }
}

public sealed class StateStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _statePath;
    private readonly string _mutexName;

    public StateStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ProfileLockTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _statePath = Path.Combine(_tempDir, "state.json");
        _mutexName = "Local\\ProfileLockTestMutex_" + Guid.NewGuid().ToString("N");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileMissing_ReturnsDefaultState()
    {
        var store = new StateStore(_statePath, _mutexName);
        var state = store.Load();

        Assert.True(state.WatchdogEnabled);
        Assert.Empty(state.Profiles);
        Assert.Empty(state.AuditLog);
    }

    [Fact]
    public void Update_PersistsProfileAndBoundsAuditLogTo100()
    {
        var store = new StateStore(_statePath, _mutexName);
        store.Update(state =>
        {
            state.Profiles["brave::Default"] = new ProtectedProfileRecord
            {
                ProfileTag = "brave::Default",
                BrowserName = "Brave",
                IsLocked = true
            };
            for (int i = 0; i < 120; i++)
            {
                StateStore.AppendAudit(state, "brave::Default", "LOCK", $"entry-{i}");
            }
        });

        var reloaded = store.Load();
        Assert.True(reloaded.Profiles.ContainsKey("BRAVE::DEFAULT"));
        Assert.True(reloaded.Profiles["brave::Default"].IsLocked);
        Assert.Equal(100, reloaded.AuditLog.Count);
        Assert.Equal("entry-119", reloaded.AuditLog[0].Detail);
    }

    [Fact]
    public void Load_WhenJsonCorrupted_FallsBackToDefaultState()
    {
        File.WriteAllText(_statePath, "{ broken json");
        var store = new StateStore(_statePath, _mutexName);
        var state = store.Load();

        Assert.NotNull(state.Profiles);
        Assert.Empty(state.Profiles);
    }
}
