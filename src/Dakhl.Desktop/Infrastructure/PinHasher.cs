using System.Security.Cryptography;
using System.Text;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Hashes and verifies the optional application PIN. A random salt is stored
/// next to the hash so two identical PINs never produce the same value.
/// </summary>
public static class PinHasher
{
    public static string Hash(string pin)
    {
        var salt = Guid.NewGuid().ToString("N");
        return salt + ":" + Compute(salt, pin);
    }

    public static bool Verify(string pin, string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return false;
        var separator = stored.IndexOf(':');
        if (separator <= 0) return false;

        var salt = stored[..separator];
        var expected = stored[(separator + 1)..];
        var actual = Compute(salt, pin);
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string Compute(string salt, string pin)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(salt + "|" + pin));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
