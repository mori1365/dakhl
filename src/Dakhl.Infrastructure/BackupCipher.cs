using System.Security.Cryptography;

namespace Dakhl.Infrastructure;

/// <summary>
/// Encrypts database backups before they leave the machine. A random salt and
/// nonce are generated per file, the key is derived from the user's passphrase
/// with PBKDF2-SHA256, and AES-256-GCM authenticates the payload so a wrong
/// passphrase or a modified file is rejected instead of silently restored.
/// </summary>
public static class BackupCipher
{
    private static readonly byte[] Magic = "DKLSYNC1"u8.ToArray();
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 210_000;

    public static void Encrypt(string sourcePath, string destinationPath, string password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("رمز رمزنگاری خالی است.", nameof(password));

        var plain = File.ReadAllBytes(sourcePath);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = DeriveKey(password, salt);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag, Magic);

            var temp = destinationPath + ".tmp";
            using (var stream = File.Create(temp))
            {
                stream.Write(Magic);
                stream.Write(salt);
                stream.Write(nonce);
                stream.Write(tag);
                stream.Write(cipher);
            }
            File.Move(temp, destinationPath, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static void Decrypt(string sourcePath, string destinationPath, string password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("رمز رمزنگاری خالی است.", nameof(password));

        var payload = File.ReadAllBytes(sourcePath);
        var headerSize = Magic.Length + SaltSize + NonceSize + TagSize;
        if (payload.Length < headerSize)
            throw new InvalidDataException("فایل همگام‌سازی معتبر نیست.");

        var magic = payload.AsSpan(0, Magic.Length);
        if (!CryptographicOperations.FixedTimeEquals(magic, Magic))
            throw new InvalidDataException("فایل همگام‌سازی با نسخه فعلی برنامه سازگار نیست.");

        var salt = payload.AsSpan(Magic.Length, SaltSize);
        var nonce = payload.AsSpan(Magic.Length + SaltSize, NonceSize);
        var tag = payload.AsSpan(Magic.Length + SaltSize + NonceSize, TagSize);
        var cipher = payload.AsSpan(headerSize);
        var plain = new byte[cipher.Length];
        var key = DeriveKey(password, salt);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, Magic);

            var temp = destinationPath + ".tmp";
            File.WriteAllBytes(temp, plain);
            File.Move(temp, destinationPath, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static byte[] DeriveKey(string password, ReadOnlySpan<byte> salt)
        => Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
}
