
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class RefreshTokenTests
{
    private static readonly DateTime Now =
        new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Expiration =
        Now.AddDays(30);

    private static string ValidHash =>
        new string('a', 64);

    private static RefreshToken CreateToken(
        DateTime? now = null,
        DateTime? expiresAt = null)
    {
        return RefreshToken.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ValidHash,
            now ?? Now,
            expiresAt ?? Expiration);
    }

    [Fact]
    public void Create_Should_Create_Valid_Token()
    {
        var id = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        var token = RefreshToken.Create(
            id,
            sessionId,
            ValidHash,
            Now,
            Expiration);

        Assert.Equal(id, token.Id);
        Assert.Equal(sessionId, token.SessionId);
        Assert.Equal(ValidHash, token.TokenHash);
        Assert.Equal(Now, token.CreatedAtUtc);
        Assert.Equal(Expiration, token.ExpiresAtUtc);

        Assert.Null(token.ConsumedAtUtc);
        Assert.Null(token.RevokedAtUtc);
        Assert.Null(token.ReplacedByTokenId);
    }

    [Fact]
    public void Create_Should_Reject_Empty_Id()
    {
        Assert.Throws<ArgumentException>(() =>
            RefreshToken.Create(
                Guid.Empty,
                Guid.NewGuid(),
                ValidHash,
                Now,
                Expiration));
    }

    [Fact]
    public void Create_Should_Reject_Empty_SessionId()
    {
        Assert.Throws<ArgumentException>(() =>
            RefreshToken.Create(
                Guid.NewGuid(),
                Guid.Empty,
                ValidHash,
                Now,
                Expiration));
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    public void Create_Should_Reject_Invalid_Hash(
        string hash)
    {
        Assert.Throws<ArgumentException>(() =>
            RefreshToken.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                hash,
                Now,
                Expiration));
    }

    [Fact]
    public void Create_Should_Reject_Expired_Token()
    {
        Assert.Throws<ArgumentException>(() =>
            CreateToken(
                Now,
                Now));
    }

    [Fact]
    public void Create_Should_Reject_NonUtc_Timestamp()
    {
        var localTime = DateTime.SpecifyKind(
            Now,
            DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            CreateToken(localTime, Expiration));
    }

    [Fact]
    public void New_Token_Should_Be_Active()
    {
        var token = CreateToken();

        Assert.True(token.IsActiveAt(Now));
    }

    [Fact]
    public void Expired_Token_Should_Not_Be_Active()
    {
        var token = CreateToken();

        Assert.False(
            token.IsActiveAt(Expiration));
    }

    [Fact]
    public void Consume_Should_Mark_Token_As_Consumed()
    {
        var token = CreateToken();

        token.Consume(Now.AddMinutes(1));

        Assert.Equal(
            Now.AddMinutes(1),
            token.ConsumedAtUtc);

        Assert.False(
            token.IsActiveAt(Now.AddMinutes(1)));
    }

    [Fact]
    public void Consume_Should_Reject_Already_Consumed_Token()
    {
        var token = CreateToken();

        token.Consume(Now.AddMinutes(1));

        Assert.Throws<InvalidOperationException>(() =>
            token.Consume(Now.AddMinutes(2)));
    }

    [Fact]
    public void Consume_Should_Reject_Expired_Token()
    {
        var token = CreateToken();

        Assert.Throws<InvalidOperationException>(() =>
            token.Consume(Expiration));
    }

    [Fact]
    public void SetReplacement_Should_Require_Consumed_Token()
    {
        var token = CreateToken();

        Assert.Throws<InvalidOperationException>(() =>
            token.SetReplacement(Guid.NewGuid()));
    }

    [Fact]
    public void SetReplacement_Should_Link_New_Token()
    {
        var token = CreateToken();
        var replacementId = Guid.NewGuid();

        token.Consume(Now.AddMinutes(1));
        token.SetReplacement(replacementId);

        Assert.Equal(
            replacementId,
            token.ReplacedByTokenId);
    }

    [Fact]
    public void SetReplacement_Should_Reject_Empty_Id()
    {
        var token = CreateToken();

        token.Consume(Now.AddMinutes(1));

        Assert.Throws<ArgumentException>(() =>
            token.SetReplacement(Guid.Empty));
    }

    [Fact]
    public void SetReplacement_Should_Reject_Self_Replacement()
    {
        var token = CreateToken();

        token.Consume(Now.AddMinutes(1));

        Assert.Throws<ArgumentException>(() =>
            token.SetReplacement(token.Id));
    }

    [Fact]
    public void SetReplacement_Should_Reject_Second_Replacement()
    {
        var token = CreateToken();

        token.Consume(Now.AddMinutes(1));
        token.SetReplacement(Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() =>
            token.SetReplacement(Guid.NewGuid()));
    }

    [Fact]
    public void Revoke_Should_Mark_Token_As_Revoked()
    {
        var token = CreateToken();
        var revokeTime = Now.AddMinutes(5);

        token.Revoke(revokeTime);

        Assert.Equal(revokeTime, token.RevokedAtUtc);

        Assert.False(token.IsActiveAt(revokeTime));
    }

    [Fact]
    public void Revoke_Should_Be_Idempotent()
    {
        var token = CreateToken();

        var firstRevokeTime = Now.AddMinutes(1);
        var secondRevokeTime = Now.AddMinutes(2);

        token.Revoke(firstRevokeTime);
        token.Revoke(secondRevokeTime);

        Assert.Equal(
            firstRevokeTime,
            token.RevokedAtUtc);
    }

    [Fact]
    public void Revoke_Should_Reject_NonUtc_Timestamp()
    {
        var token = CreateToken();

        var localTime = DateTime.SpecifyKind(
            Now,
            DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            token.Revoke(localTime));
    }

    [Fact]
    public void Token_Should_Not_Be_Active_Before_Creation()
    {
        var token = CreateToken();

        Assert.False(
            token.IsActiveAt(Now.AddSeconds(-1)));
    }

    [Fact]
    public void Consume_Should_Reject_Time_Before_Creation()
    {
        var token = CreateToken();

        Assert.Throws<InvalidOperationException>(() =>
            token.Consume(Now.AddSeconds(-1)));
    }

    [Fact]
    public void Revoke_Should_Reject_Time_Before_Creation()
    {
        var token = CreateToken();

        Assert.Throws<ArgumentException>(() =>
            token.Revoke(Now.AddSeconds(-1)));
    }
}
