using System.Security.Cryptography;
using Dakhl.Infrastructure;
using Xunit;

namespace Dakhl.Tests;

public sealed class BackupCipherTests
{
    [Fact]
    public void Encrypt_ThenDecrypt_RestoresTheExactBytes()
    {
        using var temp = new TempFolder();
        var source = Path.Combine(temp.Path, "source.db");
        var encrypted = Path.Combine(temp.Path, "backup.dkbak");
        var restored = Path.Combine(temp.Path, "restored.db");
        var payload = RandomNumberGenerator.GetBytes(8192);
        File.WriteAllBytes(source, payload);

        BackupCipher.Encrypt(source, encrypted, "correct horse battery staple");
        BackupCipher.Decrypt(encrypted, restored, "correct horse battery staple");

        Assert.Equal(payload, File.ReadAllBytes(restored));
        Assert.NotEqual(File.ReadAllBytes(source), File.ReadAllBytes(encrypted));
    }

    [Fact]
    public void Decrypt_WithWrongPassword_FailsWithoutWritingTheDatabase()
    {
        using var temp = new TempFolder();
        var source = Path.Combine(temp.Path, "source.db");
        var encrypted = Path.Combine(temp.Path, "backup.dkbak");
        var restored = Path.Combine(temp.Path, "restored.db");
        File.WriteAllText(source, "database payload");

        BackupCipher.Encrypt(source, encrypted, "right-password");

        Assert.ThrowsAny<CryptographicException>(() =>
            BackupCipher.Decrypt(encrypted, restored, "wrong-password"));
        Assert.False(File.Exists(restored));
    }

    [Fact]
    public void EncryptedFile_StartsWithTheSyncMagicHeader()
    {
        using var temp = new TempFolder();
        var source = Path.Combine(temp.Path, "source.db");
        var encrypted = Path.Combine(temp.Path, "backup.dkbak");
        File.WriteAllText(source, "database payload");

        BackupCipher.Encrypt(source, encrypted, "passphrase");

        var header = File.ReadAllBytes(encrypted).AsSpan(0, 8).ToArray();
        Assert.Equal("DKLSYNC1"u8.ToArray(), header);
    }

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "dakhl-cipher-tests", Guid.NewGuid().ToString("N"));

        public TempFolder() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch { }
        }
    }
}
