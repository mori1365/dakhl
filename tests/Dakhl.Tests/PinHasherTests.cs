using Dakhl.Infrastructure.Security;
using Xunit;

namespace Dakhl.Tests;

public sealed class PinHasherTests
{
    [Fact]
    public void Hash_And_Verify_RoundTrip()
    {
        var hash = PinHasher.Hash("1234");

        Assert.StartsWith("pbkdf2-sha256$", hash);
        Assert.True(PinHasher.Verify("1234", hash));
        Assert.False(PinHasher.Verify("0000", hash));
    }

    [Fact]
    public void Hash_ProducesDifferentValues_ForSamePin()
    {
        var a = PinHasher.Hash("1234");
        var b = PinHasher.Hash("1234");

        Assert.NotEqual(a, b);
        Assert.True(PinHasher.Verify("1234", a));
        Assert.True(PinHasher.Verify("1234", b));
    }

    [Fact]
    public void Verify_AcceptsLegacySaltedSha256()
    {
        // Legacy format produced by the previous implementation: <salt>:<sha256(salt|pin)>
        const string pin = "2580";
        const string salt = "legacy-salt";
        var legacy = salt + ":" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(salt + "|" + pin))).ToLowerInvariant();

        Assert.True(PinHasher.Verify(pin, legacy));
        Assert.False(PinHasher.Verify("9999", legacy));
        Assert.True(PinHasher.NeedsUpgrade(legacy));
    }

    [Fact]
    public void NeedsUpgrade_IsFalse_ForPbkdf2()
    {
        var hash = PinHasher.Hash("1234");
        Assert.False(PinHasher.NeedsUpgrade(hash));
    }

    [Fact]
    public void Verify_RejectsMalformedInput()
    {
        Assert.False(PinHasher.Verify("1234", null));
        Assert.False(PinHasher.Verify("1234", ""));
        Assert.False(PinHasher.Verify("1234", "garbage"));
        Assert.False(PinHasher.Verify("1234", "pbkdf2-sha256$100000$not-base64$also-not-base64"));
        Assert.False(PinHasher.Verify("1234", "salt:abc"));
    }
}
