using System.Security.Cryptography;
using BuildingHub.Identity.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BuildingHub.Identity.IntegrationTests;

[Collection(IdentityDatabaseCollection.Name)]
public sealed class SessionRepositoryTests
{
    private static IdentityDbContext CreateDbContext()
    {
        return new IdentityDbContext(
            IdentityTestDatabase.CreateOptions());
    }

    private static DateTime GetUtcNow()
    {
        return DateTimeOffset
            .FromUnixTimeSeconds(
                DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            .UtcDateTime;
    }

    private static string CreateTokenHash()
    {
        return Convert.ToHexString(
                RandomNumberGenerator.GetBytes(32))
            .ToLowerInvariant();
    }

    private static UserSession CreateSession(
        Guid userId,
        DateTime nowUtc)
    {
        return UserSession.Create(
            Guid.NewGuid(),
            userId,
            SessionClientType.Web,
            "Test Browser",
            nowUtc,
            nowUtc.AddDays(90));
    }

    private static RefreshToken CreateRefreshToken(
        Guid sessionId,
        DateTime nowUtc,
        string? tokenHash = null)
    {
        return RefreshToken.Create(
            Guid.NewGuid(),
            sessionId,
            tokenHash ?? CreateTokenHash(),
            nowUtc,
            nowUtc.AddDays(30));
    }

    private static async Task CreateUserAsync(
        IdentityDbContext db,
        Guid userId)
    {
        var userName = $"user_{userId:N}";

        var user = new ApplicationUser
        {
            Id = userId,
            UserName = userName,
            NormalizedUserName =
                userName.ToUpperInvariant()
        };

        db.Users.Add(user);

        await db.SaveChangesAsync();
    }

    private static async Task CleanupUserAsync(
        Guid userId)
    {
        await using var db = CreateDbContext();

        var sessionIds = await db.UserSessions
            .Where(x => x.UserId == userId)
            .Select(x => x.Id)
            .ToListAsync();

        await db.RefreshTokens
            .Where(x => sessionIds.Contains(x.SessionId))
            .ExecuteDeleteAsync();

        await db.UserSessions
            .Where(x => x.UserId == userId)
            .ExecuteDeleteAsync();

        await db.Users
            .Where(x => x.Id == userId)
            .ExecuteDeleteAsync();
    }

    private static async Task AssertNotPersistedAsync(
        IdentityDbContext db,
        UserSession session,
        RefreshToken refreshToken)
    {
        Assert.False(await db.UserSessions
            .AnyAsync(x => x.Id == session.Id));

        Assert.False(await db.RefreshTokens
            .AnyAsync(x => x.Id == refreshToken.Id));
    }

    private static async Task AssertRejectedAsync(
        UserSession session,
        RefreshToken refreshToken,
        string expectedParameterName)
    {
        await using var db = CreateDbContext();

        var repository = new SessionRepository(db);

        var exception =
            await Assert.ThrowsAsync<ArgumentException>(
                () => repository.CreateAsync(
                    session,
                    refreshToken));

        Assert.Equal(
            expectedParameterName,
            exception.ParamName);

        Assert.Empty(db.ChangeTracker.Entries());

        await AssertNotPersistedAsync(
            db,
            session,
            refreshToken);
    }

    [Fact]
    public async Task CreateAsync_Should_Persist_Session_And_RefreshToken()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var nowUtc = GetUtcNow();

        var session = CreateSession(userId, nowUtc);

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc);

        try
        {
            await using (var db = CreateDbContext())
            {
                await CreateUserAsync(db, userId);

                var repository = new SessionRepository(db);

                // Act
                await repository.CreateAsync(
                    session,
                    refreshToken);
            }

            // Assert
            await using var verifyDb = CreateDbContext();

            var savedSession = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == session.Id);

            var savedToken = await verifyDb.RefreshTokens
                .AsNoTracking()
                .SingleAsync(x => x.Id == refreshToken.Id);

            Assert.Equal(userId, savedSession.UserId);

            Assert.Equal(
                SessionClientType.Web,
                savedSession.ClientType);

            Assert.Equal(
                "Test Browser",
                savedSession.DeviceName);

            Assert.Equal(
                nowUtc,
                savedSession.CreatedAtUtc);

            Assert.Equal(
                nowUtc,
                savedSession.LastSeenAtUtc);

            Assert.Equal(
                nowUtc.AddDays(90),
                savedSession.AbsoluteExpiresAtUtc);

            Assert.Null(savedSession.RevokedAtUtc);
            Assert.Null(savedSession.RevocationReason);

            Assert.Equal(
                session.Id,
                savedToken.SessionId);

            Assert.Equal(
                refreshToken.TokenHash,
                savedToken.TokenHash);

            Assert.Equal(
                nowUtc,
                savedToken.CreatedAtUtc);

            Assert.Equal(
                nowUtc.AddDays(30),
                savedToken.ExpiresAtUtc);

            Assert.Null(savedToken.ConsumedAtUtc);
            Assert.Null(savedToken.RevokedAtUtc);
            Assert.Null(savedToken.ReplacedByTokenId);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Mismatched_SessionId()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        var refreshToken = CreateRefreshToken(
            Guid.NewGuid(),
            nowUtc);

        await AssertRejectedAsync(
            session,
            refreshToken,
            "refreshToken");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Token_Expiration_Beyond_Session()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        var refreshToken = RefreshToken.Create(
            Guid.NewGuid(),
            session.Id,
            CreateTokenHash(),
            nowUtc,
            nowUtc.AddDays(100));

        await AssertRejectedAsync(
            session,
            refreshToken,
            "refreshToken");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Mismatched_Creation_Time()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc.AddSeconds(1));

        await AssertRejectedAsync(
            session,
            refreshToken,
            "refreshToken");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Revoked_Session()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        session.Revoke(
            nowUtc.AddSeconds(1),
            "Test revocation");

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc);

        await AssertRejectedAsync(
            session,
            refreshToken,
            "session");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Session_With_Updated_LastSeen()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        session.UpdateLastSeenAt(
            nowUtc.AddSeconds(1));

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc);

        await AssertRejectedAsync(
            session,
            refreshToken,
            "session");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Consumed_RefreshToken()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc);

        refreshToken.Consume(
            nowUtc.AddSeconds(1));

        await AssertRejectedAsync(
            session,
            refreshToken,
            "refreshToken");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Revoked_RefreshToken()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc);

        refreshToken.Revoke(
            nowUtc.AddSeconds(1));

        await AssertRejectedAsync(
            session,
            refreshToken,
            "refreshToken");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Replaced_RefreshToken()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        var refreshToken = CreateRefreshToken(
            session.Id,
            nowUtc);

        refreshToken.Consume(
            nowUtc.AddSeconds(1));

        refreshToken.SetReplacement(
            Guid.NewGuid());

        await AssertRejectedAsync(
            session,
            refreshToken,
            "refreshToken");
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Null_Session()
    {
        var nowUtc = GetUtcNow();

        var refreshToken = CreateRefreshToken(
            Guid.NewGuid(),
            nowUtc);

        await using var db = CreateDbContext();

        var repository = new SessionRepository(db);

        var exception =
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => repository.CreateAsync(
                    null!,
                    refreshToken));

        Assert.Equal("session", exception.ParamName);

        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Null_RefreshToken()
    {
        var nowUtc = GetUtcNow();

        var session = CreateSession(
            Guid.NewGuid(),
            nowUtc);

        await using var db = CreateDbContext();

        var repository = new SessionRepository(db);

        var exception =
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => repository.CreateAsync(
                    session,
                    null!));

        Assert.Equal(
            "refreshToken",
            exception.ParamName);

        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task CreateAsync_Should_Rollback_Session_When_TokenHash_Is_Duplicate()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var nowUtc = GetUtcNow();
        var tokenHash = CreateTokenHash();

        var firstSession = CreateSession(
            userId,
            nowUtc);

        var firstToken = CreateRefreshToken(
            firstSession.Id,
            nowUtc,
            tokenHash);

        var secondSession = CreateSession(
            userId,
            nowUtc);

        var secondToken = CreateRefreshToken(
            secondSession.Id,
            nowUtc,
            tokenHash);

        try
        {
            // Create the user and the first valid session.
            await using (var db = CreateDbContext())
            {
                await CreateUserAsync(db, userId);

                var repository = new SessionRepository(db);

                await repository.CreateAsync(
                    firstSession,
                    firstToken);
            }

            // Act: attempt to save a duplicate token hash.
            await using (var db = CreateDbContext())
            {
                var repository = new SessionRepository(db);

                var exception =
                    await Assert.ThrowsAsync<DbUpdateException>(
                        () => repository.CreateAsync(
                            secondSession,
                            secondToken));

                var postgresException =
                    Assert.IsType<PostgresException>(
                        exception.InnerException);

                Assert.Equal(
                    PostgresErrorCodes.UniqueViolation,
                    postgresException.SqlState);

                Assert.Equal(
                    "ux_refresh_tokens_hash",
                    postgresException.ConstraintName);
            }

            // Assert using a fresh DbContext.
            await using var verifyDb = CreateDbContext();

            // The failed operation must not persist either entity.
            await AssertNotPersistedAsync(
                verifyDb,
                secondSession,
                secondToken);

            // The original session and token must remain intact.
            Assert.True(await verifyDb.UserSessions
                .AnyAsync(x => x.Id == firstSession.Id));

            Assert.True(await verifyDb.RefreshTokens
                .AnyAsync(x => x.Id == firstToken.Id));

            Assert.Equal(
                1,
                await verifyDb.UserSessions
                    .CountAsync(x => x.UserId == userId));

            Assert.Equal(
                1,
                await verifyDb.RefreshTokens
                    .CountAsync(x => x.TokenHash == tokenHash));
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }


    [Fact]
    public async Task CreateAsync_ConcurrentWith_RevokeAll_ShouldPreserveConsistentSessionState()
    {
        var userId = Guid.NewGuid();
        var nowUtc = GetUtcNow();

        var session = CreateSession(userId, nowUtc);
        var refreshToken = CreateRefreshToken(session.Id, nowUtc);

        try
        {
            await using (var seedDb = CreateDbContext())
            {
                await CreateUserAsync(seedDb, userId);
            }

            await using var createDb = CreateDbContext();
            await using var revokeDb = CreateDbContext();

            var createRepository = new SessionRepository(createDb);
            var revokeRepository = new SessionRepository(revokeDb);

            var createTask = createRepository.CreateAsync(
                session,
                refreshToken);

            var revokeTask = revokeRepository.RevokeAllAsync(
                userId,
                nowUtc,
                "TestLogoutAll");

            await Task.WhenAll(createTask, revokeTask);

            var revokedCount = await revokeTask;

            await using var verifyDb = CreateDbContext();

            var savedSession = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == session.Id);

            var savedToken = await verifyDb.RefreshTokens
                .AsNoTracking()
                .SingleAsync(x => x.Id == refreshToken.Id);

            if (revokedCount == 1)
            {
                // Create happened before Logout All.
                Assert.NotNull(savedSession.RevokedAtUtc);
                Assert.Equal(
                    "TestLogoutAll",
                    savedSession.RevocationReason);

                Assert.NotNull(savedToken.RevokedAtUtc);
            }
            else
            {
                // Logout All happened before Create.
                Assert.Equal(0, revokedCount);

                Assert.Null(savedSession.RevokedAtUtc);
                Assert.Null(savedToken.RevokedAtUtc);
            }
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

}