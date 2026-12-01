using OptimaFY.Core.Security;
using Xunit;

namespace OptimaFY.Tests.Identity;

/// <summary>
/// The password store is the one place a credential exists in this platform, so the hashing contract
/// is pinned: salted, verifiable, forward-compatible with a higher cost and safe on a corrupt row.
/// </summary>
public sealed class PasswordHasherTests
{
    [Fact]
    public void A_hash_verifies_against_its_own_password()
    {
        var encoded = PasswordHasher.Hash("Optima#2026-dev");

        Assert.True(PasswordHasher.Verify("Optima#2026-dev", encoded));
    }

    [Fact]
    public void The_hash_never_contains_the_password()
    {
        var encoded = PasswordHasher.Hash("Optima#2026-dev");

        Assert.DoesNotContain("Optima#2026-dev", encoded, StringComparison.Ordinal);
        Assert.StartsWith("pbkdf2-sha256$", encoded, StringComparison.Ordinal);
        Assert.Equal(4, encoded.Split('$').Length);
    }

    [Fact]
    public void The_same_password_hashes_differently_each_time()
    {
        Assert.NotEqual(PasswordHasher.Hash("Optima#2026-dev"), PasswordHasher.Hash("Optima#2026-dev"));
    }

    [Fact]
    public void A_wrong_password_does_not_verify()
    {
        var encoded = PasswordHasher.Hash("Optima#2026-dev");

        Assert.False(PasswordHasher.Verify("Optima#2026-dve", encoded));
        Assert.False(PasswordHasher.Verify(string.Empty, encoded));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2-sha256$abc$c2FsdA==$aGFzaA==")]
    [InlineData("md5$1$c2FsdA==$aGFzaA==")]
    [InlineData("pbkdf2-sha256$210000$***$***")]
    public void A_malformed_row_reads_as_a_wrong_password(string encoded)
    {
        Assert.False(PasswordHasher.Verify("Optima#2026-dev", encoded));
        Assert.True(PasswordHasher.NeedsRehash(encoded));
    }

    [Fact]
    public void A_hash_written_at_a_lower_cost_asks_to_be_rehashed()
    {
        var weak = PasswordHasher.Hash("Optima#2026-dev", iterations: 1_000);

        Assert.True(PasswordHasher.Verify("Optima#2026-dev", weak));
        Assert.True(PasswordHasher.NeedsRehash(weak));
        Assert.False(PasswordHasher.NeedsRehash(PasswordHasher.Hash("Optima#2026-dev")));
    }
}
