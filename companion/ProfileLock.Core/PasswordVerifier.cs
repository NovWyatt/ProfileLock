using System.Security.Cryptography;
using System.Text;

namespace ProfileLock.Core;

public static class PasswordVerifier
{
    public const int MinIterations = 100_000;
    public const int DefaultIterations = 600_000;
    public const int DerivedKeyLength = 32;

    public static (string SaltBase64, int Iterations, string HashBase64) CreateVerifier(
        string password,
        int iterations = DefaultIterations)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Password cannot be empty.", nameof(password));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            DerivedKeyLength);

        return (Convert.ToBase64String(salt), iterations, Convert.ToBase64String(hash));
    }

    public static bool Verify(string password, string? saltBase64, int iterations, string? expectedHashBase64)
    {
        if (string.IsNullOrEmpty(password) ||
            string.IsNullOrWhiteSpace(saltBase64) ||
            string.IsNullOrWhiteSpace(expectedHashBase64) ||
            iterations < MinIterations ||
            iterations > 5_000_000)
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(saltBase64);
            byte[] expectedHash = Convert.FromBase64String(expectedHashBase64);
            if (salt.Length < 8 || expectedHash.Length != DerivedKeyLength)
            {
                return false;
            }

            byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                DerivedKeyLength);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static TimeSpan ComputeCooldown(int failedAttempts)
    {
        return failedAttempts switch
        {
            < 3 => TimeSpan.Zero,
            3 => TimeSpan.FromSeconds(5),
            4 => TimeSpan.FromSeconds(15),
            5 => TimeSpan.FromSeconds(30),
            <= 7 => TimeSpan.FromSeconds(60),
            _ => TimeSpan.FromMinutes(5)
        };
    }
}
