using BuildingHub.Identity.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Security.Cryptography;
using Xunit;

namespace BuildingHub.Identity.IntegrationTests;

[Collection(IdentityDatabaseCollection.Name)]
public sealed class RefreshTokenRotationRepositoryTests
{
    private static readonly DateTime CreatedAtUtc =
        new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime RotationAtUtc =
        CreatedAtUtc.AddMinutes(20);

    private static IdentityDbContext CreateDbContext()
    {
        return new IdentityDbContext(
            IdentityTestDatabase.CreateOptions());
    }

    private static string CreateTokenHash()
    {
        return Convert.ToHexString(
                RandomNumberGenerator.GetBytes(32))
            .ToLowerInvariant();
    }

    private static async Task<SeedData> SeedSessionAsync(
        Guid userId)
    {
        await using var db = CreateDbContext();

        var userName = $"user_{userId:N}";

        db.Users.Add(new ApplicationUser
        {
            Id = userId,
            UserName = userName,
            NormalizedUserName =
                userName.ToUpperInvariant()
        });

        await db.SaveChangesAsync();

        var session = UserSession.Create(
            Guid.NewGuid(),
            userId,
            SessionClientType.Web,
            "Rotation Test Browser",
            CreatedAtUtc,
            CreatedAtUtc.AddDays(90));

        var token = RefreshToken.Create(
            Guid.NewGuid(),
            session.Id,
            CreateTokenHash(),
            CreatedAtUtc,
            CreatedAtUtc.AddDays(30));

        var repository = new SessionRepository(db);

        await repository.CreateAsync(
            session,
            token);

        return new SeedData(
            session.Id,
            token.Id,
            token.TokenHash);
    }

    private static async Task CleanupUserAsync(
        Guid userId)
    {
        await using var db = CreateDbContext();

        var sessionIds = db.UserSessions
            .Where(x => x.UserId == userId)
            .Select(x => x.Id);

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

    private static RefreshTokenRotationDecision
        CreateSuccessfulDecision(
            RefreshTokenRotationContext context,
            DateTime nowUtc,
            Guid replacementId,
            string replacementHash)
    {
        context.CurrentToken.Consume(nowUtc);

        context.Session.UpdateLastSeenAt(nowUtc);

        var expiresAtUtc = nowUtc.AddDays(30);

        if (expiresAtUtc >
            context.Session.AbsoluteExpiresAtUtc)
        {
            expiresAtUtc =
                context.Session.AbsoluteExpiresAtUtc;
        }

        var replacementToken = RefreshToken.Create(
            replacementId,
            context.Session.Id,
            replacementHash,
            nowUtc,
            expiresAtUtc);

        return RefreshTokenRotationDecision.Success(
            replacementToken);
    }

    [Fact]
    public async Task RotateAsync_Should_Consume_Old_Token_And_Persist_Replacement()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var replacementId = Guid.NewGuid();
        var replacementHash = CreateTokenHash();

        try
        {
            var seed = await SeedSessionAsync(userId);

            RefreshTokenRotationStatus status;

            // Act
            await using (var db = CreateDbContext())
            {
                var repository =
                    new RefreshTokenRotationRepository(db);

                status = await repository.RotateAsync(
                    seed.TokenHash,
                    context => CreateSuccessfulDecision(
                        context,
                        RotationAtUtc,
                        replacementId,
                        replacementHash));

                Assert.Empty(
                    db.ChangeTracker.Entries());
            }

            // Assert
            Assert.Equal(
                RefreshTokenRotationStatus.Success,
                status);

            await using var verifyDb = CreateDbContext();

            var session = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == seed.SessionId);

            var tokens = await verifyDb.RefreshTokens
                .AsNoTracking()
                .Where(x => x.SessionId == seed.SessionId)
                .ToListAsync();

            Assert.Equal(2, tokens.Count);

            var oldToken = Assert.Single(
                tokens,
                x => x.Id == seed.TokenId);

            var newToken = Assert.Single(
                tokens,
                x => x.Id == replacementId);

            Assert.Equal(
                RotationAtUtc,
                oldToken.ConsumedAtUtc);

            Assert.Equal(
                replacementId,
                oldToken.ReplacedByTokenId);

            Assert.Null(oldToken.RevokedAtUtc);

            Assert.Equal(
                seed.TokenHash,
                oldToken.TokenHash);

            Assert.Equal(
                replacementHash,
                newToken.TokenHash);

            Assert.Equal(
                seed.SessionId,
                newToken.SessionId);

            Assert.Equal(
                RotationAtUtc,
                newToken.CreatedAtUtc);

            Assert.Equal(
                RotationAtUtc.AddDays(30),
                newToken.ExpiresAtUtc);

            Assert.Null(newToken.ConsumedAtUtc);
            Assert.Null(newToken.RevokedAtUtc);
            Assert.Null(newToken.ReplacedByTokenId);

            Assert.False(
                oldToken.IsActiveAt(RotationAtUtc));

            Assert.True(
                newToken.IsActiveAt(RotationAtUtc));

            Assert.Equal(
                RotationAtUtc,
                session.LastSeenAtUtc);

            Assert.Equal(
                CreatedAtUtc.AddDays(90),
                session.AbsoluteExpiresAtUtc);

            Assert.Null(session.RevokedAtUtc);

            Assert.Single(
                tokens,
                x => x.ConsumedAtUtc is null &&
                     x.RevokedAtUtc is null);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Unknown_Token_Without_Executing_Operation()
    {
        // Arrange
        var unknownHash = CreateTokenHash();
        var operationCalled = false;

        await using var db = CreateDbContext();

        var repository =
            new RefreshTokenRotationRepository(db);

        // Act
        var status = await repository.RotateAsync(
            unknownHash,
            _ =>
            {
                operationCalled = true;

                return RefreshTokenRotationDecision.Failure(
                    RefreshTokenRotationStatus.InvalidToken);
            });

        // Assert
        Assert.Equal(
            RefreshTokenRotationStatus.InvalidToken,
            status);

        Assert.False(operationCalled);

        Assert.Empty(
            db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task RotateAsync_Should_Not_Persist_Changes_For_Failed_Decision()
    {
        // Arrange
        var userId = Guid.NewGuid();

        try
        {
            var seed = await SeedSessionAsync(userId);

            RefreshTokenRotationStatus status;

            // Act
            await using (var db = CreateDbContext())
            {
                var repository =
                    new RefreshTokenRotationRepository(db);

                status = await repository.RotateAsync(
                    seed.TokenHash,
                    context =>
                    {
                        // Simulate accidental domain changes.
                        context.CurrentToken.Consume(
                            RotationAtUtc);

                        context.Session.UpdateLastSeenAt(
                            RotationAtUtc);

                        return RefreshTokenRotationDecision
                            .Failure(
                                RefreshTokenRotationStatus
                                    .InvalidToken);
                    });

                Assert.Empty(
                    db.ChangeTracker.Entries());
            }

            // Assert
            Assert.Equal(
                RefreshTokenRotationStatus.InvalidToken,
                status);

            await using var verifyDb = CreateDbContext();

            var session = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == seed.SessionId);

            var token = await verifyDb.RefreshTokens
                .AsNoTracking()
                .SingleAsync(x => x.SessionId == seed.SessionId);

            Assert.Equal(
                CreatedAtUtc,
                session.LastSeenAtUtc);

            Assert.Null(session.RevokedAtUtc);

            Assert.Null(token.ConsumedAtUtc);
            Assert.Null(token.RevokedAtUtc);
            Assert.Null(token.ReplacedByTokenId);

            Assert.True(
                token.IsActiveAt(RotationAtUtc));
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    [Fact]
    public async Task RotateAsync_Should_Persist_Session_Revocation_When_Reuse_Is_Detected()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var replacementId = Guid.NewGuid();
        var replacementHash = CreateTokenHash();
        var reuseAtUtc = RotationAtUtc.AddMinutes(1);

        try
        {
            var seed = await SeedSessionAsync(userId);

            // First rotation
            await using (var db = CreateDbContext())
            {
                var repository =
                    new RefreshTokenRotationRepository(db);

                var firstStatus =
                    await repository.RotateAsync(
                        seed.TokenHash,
                        context => CreateSuccessfulDecision(
                            context,
                            RotationAtUtc,
                            replacementId,
                            replacementHash));

                Assert.Equal(
                    RefreshTokenRotationStatus.Success,
                    firstStatus);
            }

            RefreshTokenRotationStatus reuseStatus;

            // Act: reuse the consumed token
            await using (var db = CreateDbContext())
            {
                var repository =
                    new RefreshTokenRotationRepository(db);

                reuseStatus = await repository.RotateAsync(
                    seed.TokenHash,
                    context =>
                    {
                        Assert.NotNull(
                            context.CurrentToken.ConsumedAtUtc);

                        Assert.Equal(
                            replacementId,
                            context.CurrentToken
                                .ReplacedByTokenId);

                        Assert.True(
                            context.Session.IsActiveAt(
                                reuseAtUtc));

                        context.Session.Revoke(
                            reuseAtUtc,
                            "RefreshTokenReuse");

                        return RefreshTokenRotationDecision
                            .Failure(
                                RefreshTokenRotationStatus
                                    .ReuseDetected);
                    });

                Assert.Empty(
                    db.ChangeTracker.Entries());
            }

            // Assert
            Assert.Equal(
                RefreshTokenRotationStatus.ReuseDetected,
                reuseStatus);

            await using var verifyDb = CreateDbContext();

            var session = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == seed.SessionId);

            Assert.Equal(
                reuseAtUtc,
                session.RevokedAtUtc);

            Assert.Equal(
                "RefreshTokenReuse",
                session.RevocationReason);

            Assert.False(
                session.IsActiveAt(reuseAtUtc));

            var tokens = await verifyDb.RefreshTokens
                .AsNoTracking()
                .Where(x => x.SessionId == seed.SessionId)
                .ToListAsync();

            Assert.Equal(2, tokens.Count);

            var oldToken = Assert.Single(
                tokens,
                x => x.Id == seed.TokenId);

            var newToken = Assert.Single(
                tokens,
                x => x.Id == replacementId);

            Assert.Equal(
                RotationAtUtc,
                oldToken.ConsumedAtUtc);

            Assert.Equal(
                replacementId,
                oldToken.ReplacedByTokenId);

            Assert.Null(newToken.ConsumedAtUtc);
            Assert.NotNull(oldToken.RevokedAtUtc);
            Assert.Equal(reuseAtUtc, oldToken.RevokedAtUtc);

            Assert.NotNull(newToken.RevokedAtUtc);
            Assert.Equal(reuseAtUtc, newToken.RevokedAtUtc);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    [Fact]
    public async Task RotateAsync_Should_Rollback_All_Changes_When_Replacement_Insert_Fails()
    {
        // Arrange
        var firstUserId = Guid.NewGuid();
        var secondUserId = Guid.NewGuid();

        var replacementId = Guid.NewGuid();

        var operationCalled = false;

        try
        {
            var firstSeed =
                await SeedSessionAsync(firstUserId);

            var secondSeed =
                await SeedSessionAsync(secondUserId);

            // Intentionally use an existing token hash.
            var duplicateHash = secondSeed.TokenHash;

            // Act
            await using (var db = CreateDbContext())
            {
                var repository =
                    new RefreshTokenRotationRepository(db);

                var exception =
                    await Assert.ThrowsAsync<DbUpdateException>(
                        () => repository.RotateAsync(
                            firstSeed.TokenHash,
                            context =>
                            {
                                operationCalled = true;

                                return CreateSuccessfulDecision(
                                    context,
                                    RotationAtUtc,
                                    replacementId,
                                    duplicateHash);
                            }));

                var postgresException =
                    Assert.IsType<PostgresException>(
                        exception.InnerException);

                Assert.Equal(
                    PostgresErrorCodes.UniqueViolation,
                    postgresException.SqlState);

                Assert.Equal(
                    "ux_refresh_tokens_hash",
                    postgresException.ConstraintName);

                Assert.True(operationCalled);

                Assert.Empty(
                    db.ChangeTracker.Entries());

                Assert.Null(
                    db.Database.CurrentTransaction);
            }

            // Assert using a fresh DbContext.
            await using var verifyDb = CreateDbContext();

            var firstSession = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == firstSeed.SessionId);

            var secondSession = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == secondSeed.SessionId);

            var firstToken = await verifyDb.RefreshTokens
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == firstSeed.TokenId);

            var secondToken = await verifyDb.RefreshTokens
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == secondSeed.TokenId);

            // First session must remain unchanged.
            Assert.Equal(
                CreatedAtUtc,
                firstSession.LastSeenAtUtc);

            Assert.Null(firstSession.RevokedAtUtc);

            Assert.Null(firstToken.ConsumedAtUtc);
            Assert.Null(firstToken.RevokedAtUtc);
            Assert.Null(firstToken.ReplacedByTokenId);

            Assert.Equal(
                firstSeed.TokenHash,
                firstToken.TokenHash);

            Assert.True(
                firstToken.IsActiveAt(RotationAtUtc));

            // Second session must remain unchanged.
            Assert.Equal(
                CreatedAtUtc,
                secondSession.LastSeenAtUtc);

            Assert.Null(secondSession.RevokedAtUtc);

            Assert.Null(secondToken.ConsumedAtUtc);
            Assert.Null(secondToken.RevokedAtUtc);
            Assert.Null(secondToken.ReplacedByTokenId);

            Assert.Equal(
                secondSeed.TokenHash,
                secondToken.TokenHash);

            Assert.True(
                secondToken.IsActiveAt(RotationAtUtc));

            // Replacement token must not exist.
            var replacementExists =
                await verifyDb.RefreshTokens
                    .AnyAsync(x => x.Id == replacementId);

            Assert.False(replacementExists);

            // Each session must still have exactly one token.
            Assert.Equal(
                1,
                await verifyDb.RefreshTokens.CountAsync(
                    x => x.SessionId == firstSeed.SessionId));

            Assert.Equal(
                1,
                await verifyDb.RefreshTokens.CountAsync(
                    x => x.SessionId == secondSeed.SessionId));
        }
        finally
        {
            try
            {
                await CleanupUserAsync(firstUserId);
            }
            finally
            {
                await CleanupUserAsync(secondUserId);
            }
        }
    }

    [Fact]
    public async Task RotateAsync_Concurrent_Requests_Should_Allow_Only_One_Success()
    {
        // Arrange
        var userId = Guid.NewGuid();

        var firstReplacementId = Guid.NewGuid();
        var secondReplacementId = Guid.NewGuid();

        var firstReplacementHash = CreateTokenHash();
        var secondReplacementHash = CreateTokenHash();

        using var timeout =
            new CancellationTokenSource(
                TimeSpan.FromSeconds(30));

        var startGate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var firstReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var secondReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var seed = await SeedSessionAsync(userId);

            async Task<RefreshTokenRotationStatus> RotateAsync(
                Guid replacementId,
                string replacementHash,
                TaskCompletionSource<bool> ready)
            {
                await using var db = CreateDbContext();

                var repository =
                    new RefreshTokenRotationRepository(db);

                ready.TrySetResult(true);

                await startGate.Task.WaitAsync(
                    timeout.Token);

                var status = await repository.RotateAsync(
                    seed.TokenHash,
                    context =>
                    {
                        // The second request must observe
                        // the committed state of the first.

                        if (context.CurrentToken.ConsumedAtUtc
                            is not null)
                        {
                            context.Session.Revoke(
                                RotationAtUtc,
                                "RefreshTokenReuse");

                            return RefreshTokenRotationDecision
                                .Failure(
                                    RefreshTokenRotationStatus
                                        .ReuseDetected);
                        }

                        return CreateSuccessfulDecision(
                            context,
                            RotationAtUtc,
                            replacementId,
                            replacementHash);
                    },
                    timeout.Token);

                Assert.Empty(
                    db.ChangeTracker.Entries());

                Assert.Null(
                    db.Database.CurrentTransaction);

                return status;
            }

            // Act
            var firstTask = RotateAsync(
                firstReplacementId,
                firstReplacementHash,
                firstReady);

            var secondTask = RotateAsync(
                secondReplacementId,
                secondReplacementHash,
                secondReady);

            await Task.WhenAll(
                    firstReady.Task,
                    secondReady.Task)
                .WaitAsync(timeout.Token);

            // Release both requests.
            startGate.TrySetResult(true);

            var results = await Task.WhenAll(
                firstTask,
                secondTask);

            // Assert: exactly one successful rotation.
            Assert.Single(
                results,
                x => x ==
                    RefreshTokenRotationStatus.Success);

            Assert.Single(
                results,
                x => x ==
                    RefreshTokenRotationStatus.ReuseDetected);

            var winningReplacementId =
                results[0] ==
                    RefreshTokenRotationStatus.Success
                    ? firstReplacementId
                    : secondReplacementId;

            var losingReplacementId =
                results[0] ==
                    RefreshTokenRotationStatus.Success
                    ? secondReplacementId
                    : firstReplacementId;

            var winningReplacementHash =
                results[0] ==
                    RefreshTokenRotationStatus.Success
                    ? firstReplacementHash
                    : secondReplacementHash;

            // Verify the actual database state.
            await using var verifyDb = CreateDbContext();

            var session = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(
                    x => x.Id == seed.SessionId);

            var tokens = await verifyDb.RefreshTokens
                .AsNoTracking()
                .Where(
                    x => x.SessionId == seed.SessionId)
                .ToListAsync();

            Assert.Equal(2, tokens.Count);

            var oldToken = Assert.Single(
                tokens,
                x => x.Id == seed.TokenId);

            var newToken = Assert.Single(
                tokens,
                x => x.Id == winningReplacementId);

            // Verify the original token.
            Assert.Equal(
                RotationAtUtc,
                oldToken.ConsumedAtUtc);

            Assert.Equal(
                winningReplacementId,
                oldToken.ReplacedByTokenId);

            Assert.False(
                oldToken.IsActiveAt(RotationAtUtc));

            // Verify the replacement token.
            Assert.Equal(
                winningReplacementHash,
                newToken.TokenHash);

            Assert.Equal(
                seed.SessionId,
                newToken.SessionId);

            Assert.Null(newToken.ConsumedAtUtc);

            Assert.Null(newToken.ReplacedByTokenId);

            Assert.DoesNotContain(
                tokens,
                x => x.Id == losingReplacementId);

            // Verify session revocation.
            Assert.Equal(
                RotationAtUtc,
                session.RevokedAtUtc);

            Assert.Equal(
                "RefreshTokenReuse",
                session.RevocationReason);

            Assert.Equal(
                RotationAtUtc,
                session.LastSeenAtUtc);

            Assert.False(
                session.IsActiveAt(RotationAtUtc));

            Assert.Equal(
                CreatedAtUtc.AddDays(90),
                session.AbsoluteExpiresAtUtc);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    private sealed record SeedData(
        Guid SessionId,
        Guid TokenId,
        string TokenHash);
}