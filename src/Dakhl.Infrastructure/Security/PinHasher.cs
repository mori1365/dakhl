using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Dakhl.Infrastructure.Security;

/// <summary>
/// Hashes and verifies the optional application PIN.
/// New hashes use PBKDF2-HMAC-SHA256 with a per-PIN random salt. Legacy
/// salted SHA-256 hashes are still accepted for verification so existing
/// installs unlock without interruption; the next PIN change rehashes.
/// </summary>
public static class PinHasher
{
    private const string Prefix = "pbkdf2-sha256";
    private const int DefaultIterations = 100_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static string Hash(string pin)
    {
        ArgumentNullException.ThrowIfNull(pin);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(pin),
            salt,
            DefaultIterations,
            HashAlgorithmName.SHA256,
            HashSize);

        return string.Join("$",
            Prefix,
            DefaultIterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt),
            Convert.ToBase64String(hash));
    }

    public static bool Verify(string pin, string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored) || pin is null) return false;

        if (stored.StartsWith(Prefix + "$", StringComparison.Ordinal))
            return VerifyPbkdf2(pin, stored);

        return VerifyLegacySha256(pin, stored);
    }

    public static bool NeedsUpgrade(string? stored)
        => !string.IsNullOrWhiteSpace(stored)
           && !stored.StartsWith(Prefix + "$", StringComparison.Ordinal);

    private static bool VerifyPbkdf2(string pin, string stored)
    {
        // Format: pbkdf2-sha256$<iterations>$<saltB64>$<hashB64>
        var parts = stored.Split('$');
        if (parts.Length != 4) return false;
        if (!string.Equals(parts[0], Prefix, StringComparison.Ordinal)) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations <= 0)
            return false;

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length == 0 || expected.Length == 0) return false;

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(pin),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expected.Length);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static bool VerifyLegacySha256(string pin, string stored)
    {
        // Legacy format: <salt>:<lowercase-hex-sha256(salt + "|" + pin)>
        var separator = stored.IndexOf(':');
        if (separator <= 0 || separator == stored.Length - 1) return false;

        var salt = stored[..separator];
        var expectedHex = stored[(separator + 1)..];
        if (expectedHex.Length != 64) return false;

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(expectedHex);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(salt + "|" + pin));
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
