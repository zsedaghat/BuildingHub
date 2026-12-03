
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class UserSessionTests
{
    private static readonly DateTime Now =
        new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Expiration =
        Now.AddDays(90);

    private static UserSession CreateSession(
        DateTime? now = null,
        DateTime? expiresAt = null,
        SessionClientType clientType = SessionClientType.Mobile,
        string? deviceName = "Samsung S23")
    {
        return UserSession.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            clientType,
            deviceName,
            now ?? Now,
            expiresAt ?? Expiration);
    }

    [Fact]
    public void Create_Should_Create_Valid_Session()
    {
        var id = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var session = UserSession.Create(
            id,
            userId,
            SessionClientType.Mobile,
            "Samsung S23",
            Now,
            Expiration);

        Assert.Equal(id, session.Id);
        Assert.Equal(userId, session.UserId);
        Assert.Equal(SessionClientType.Mobile, session.ClientType);
        Assert.Equal("Samsung S23", session.DeviceName);

        Assert.Equal(Now, session.CreatedAtUtc);
        Assert.Equal(Now, session.LastSeenAtUtc);
        Assert.Equal(Expiration, session.AbsoluteExpiresAtUtc);

        Assert.Null(session.RevokedAtUtc);
        Assert.Null(session.RevocationReason);
    }

    [Fact]
    public void Create_Should_Reject_Empty_Id()
    {
        Assert.Throws<ArgumentException>(() =>
            UserSession.Create(
                Guid.Empty,
                Guid.NewGuid(),
                SessionClientType.Mobile,
                null,
                Now,
                Expiration));
    }

    [Fact]
    public void Create_Should_Reject_Empty_UserId()
    {
        Assert.Throws<ArgumentException>(() =>
            UserSession.Create(
                Guid.NewGuid(),
                Guid.Empty,
                SessionClientType.Mobile,
                null,
                Now,
                Expiration));
    }

    [Fact]
    public void Create_Should_Reject_Invalid_ClientType()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CreateSession(
                clientType: (SessionClientType)99));
    }

    [Fact]
    public void Create_Should_Reject_Expired_Session()
    {
        Assert.Throws<ArgumentException>(() =>
            CreateSession(
                now: Now,
                expiresAt: Now));
    }

    [Fact]
    public void Create_Should_Reject_Overlong_DeviceName()
    {
        var deviceName = new string('A', 101);

        Assert.Throws<ArgumentException>(() =>
            CreateSession(deviceName: deviceName));
    }

    [Fact]
    public void Create_Should_Reject_NonUtc_CreatedAt()
    {
        var localTime = DateTime.SpecifyKind(
            Now,
            DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            CreateSession(now: localTime));
    }

    [Fact]
    public void Create_Should_Reject_NonUtc_Expiration()
    {
        var localExpiration = DateTime.SpecifyKind(
            Expiration,
            DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            CreateSession(expiresAt: localExpiration));
    }

    [Fact]
    public void New_Session_Should_Be_Active()
    {
        var session = CreateSession();

        Assert.True(session.IsActiveAt(Now));
    }

    [Fact]
    public void Session_Should_Not_Be_Active_Before_Creation()
    {
        var session = CreateSession();

        Assert.False(
            session.IsActiveAt(Now.AddSeconds(-1)));
    }

    [Fact]
    public void Expired_Session_Should_Not_Be_Active()
    {
        var session = CreateSession();

        Assert.False(
            session.IsActiveAt(Expiration));
    }

    [Fact]
    public void UpdateLastSeenAt_Should_Update_Timestamp()
    {
        var session = CreateSession();
        var newTime = Now.AddMinutes(10);

        session.UpdateLastSeenAt(newTime);

        Assert.Equal(
            newTime,
            session.LastSeenAtUtc);
    }

    [Fact]
    public void UpdateLastSeenAt_Should_Reject_Backward_Time()
    {
        var session = CreateSession();

        session.UpdateLastSeenAt(
            Now.AddMinutes(10));

        Assert.Throws<InvalidOperationException>(() =>
            session.UpdateLastSeenAt(
                Now.AddMinutes(5)));
    }

    [Fact]
    public void UpdateLastSeenAt_Should_Reject_Expired_Session()
    {
        var session = CreateSession();

        Assert.Throws<InvalidOperationException>(() =>
            session.UpdateLastSeenAt(Expiration));
    }

    [Fact]
    public void Revoke_Should_Mark_Session_As_Revoked()
    {
        var session = CreateSession();

        var revokeTime = Now.AddMinutes(5);

        session.Revoke(revokeTime, "UserLogout");

        Assert.Equal(revokeTime, session.RevokedAtUtc);
        Assert.Equal("UserLogout", session.RevocationReason);

        Assert.False(session.IsActiveAt(revokeTime));
    }

    [Fact]
    public void Revoke_Should_Be_Idempotent()
    {
        var session = CreateSession();

        var firstTime = Now.AddMinutes(1);
        var secondTime = Now.AddMinutes(2);

        session.Revoke(firstTime, "UserLogout");
        session.Revoke(secondTime, "AdminRevocation");

        Assert.Equal(firstTime, session.RevokedAtUtc);
        Assert.Equal("UserLogout", session.RevocationReason);
    }

    [Fact]
    public void Revoke_Should_Reject_Time_Before_Creation()
    {
        var session = CreateSession();

        Assert.Throws<ArgumentException>(() =>
            session.Revoke(Now.AddSeconds(-1)));
    }

    [Fact]
    public void Revoke_Should_Reject_Overlong_Reason()
    {
        var session = CreateSession();

        var reason = new string('A', 101);

        Assert.Throws<ArgumentException>(() =>
            session.Revoke(
                Now.AddMinutes(1),
                reason));
    }
}
