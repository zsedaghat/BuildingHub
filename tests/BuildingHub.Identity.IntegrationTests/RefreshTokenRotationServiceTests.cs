using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using BuildingHub.Identity.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.DependencyInjection;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BuildingHub.Identity.IntegrationTests;

[Collection(IdentityDatabaseCollection.Name)]
public sealed class RefreshTokenRotationServiceTests
{
    private const string Issuer =
        "BuildingHub.Identity.Tests";

    private const string Audience =
        "BuildingHub.Api.Tests";

    private static readonly DateTime CreatedAtUtc =
        new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    // -------------------------------------------------
    // 1. Successful rotation
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Persist_Replacement_And_Return_Valid_Tokens()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        var signingKey = CreateSigningKey();

        await using var provider =
            CreateServiceProvider(signingKey, clock);

        try
        {
            await CreateUserAsync(userId);

            var initial = await CreateSessionAsync(
                provider,
                userId);

            var rotationAtUtc =
                CreatedAtUtc.AddMinutes(20);

            clock.SetUtcNow(rotationAtUtc);

            var result = await RotateAsync(
                provider,
                initial.RefreshToken);

            var rotated = AssertSuccess(result);

            Assert.Equal(
                initial.SessionId,
                rotated.SessionId);

            Assert.NotEqual(
                initial.AccessToken,
                rotated.AccessToken);

            Assert.NotEqual(
                initial.RefreshToken,
                rotated.RefreshToken);

            Assert.Equal(
                rotationAtUtc.AddMinutes(15),
                rotated.AccessTokenExpiresAtUtc);

            Assert.Equal(
                rotationAtUtc.AddDays(30),
                rotated.RefreshTokenExpiresAtUtc);

            Assert.Equal(
                initial.SessionExpiresAtUtc,
                rotated.SessionExpiresAtUtc);

            await using var db = CreateDbContext();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == initial.SessionId);

            var tokens = await GetTokensAsync(
                db,
                session.Id);

            Assert.Equal(2, tokens.Count);

            var oldToken = FindToken(
                tokens,
                initial.RefreshToken);

            var newToken = FindToken(
                tokens,
                rotated.RefreshToken);

            Assert.NotEqual(
                oldToken.Id,
                newToken.Id);

            Assert.Equal(
                rotationAtUtc,
                oldToken.ConsumedAtUtc);

            Assert.Equal(
                newToken.Id,
                oldToken.ReplacedByTokenId);

            Assert.Null(oldToken.RevokedAtUtc);

            Assert.Equal(
                rotationAtUtc,
                newToken.CreatedAtUtc);

            Assert.Equal(
                rotated.RefreshTokenExpiresAtUtc,
                newToken.ExpiresAtUtc);

            Assert.Equal(
                session.Id,
                newToken.SessionId);

            Assert.Null(newToken.ConsumedAtUtc);
            Assert.Null(newToken.RevokedAtUtc);
            Assert.Null(newToken.ReplacedByTokenId);

            Assert.Equal(
                userId,
                session.UserId);

            Assert.Equal(
                CreatedAtUtc,
                session.CreatedAtUtc);

            Assert.Equal(
                rotationAtUtc,
                session.LastSeenAtUtc);

            Assert.Equal(
                initial.SessionExpiresAtUtc,
                session.AbsoluteExpiresAtUtc);

            Assert.Null(session.RevokedAtUtc);

            Assert.Equal(
                43,
                rotated.RefreshToken.Length);

            Assert.Matches(
                @"^[A-Za-z0-9_-]{43}$",
                rotated.RefreshToken);

            Assert.NotEqual(
                rotated.RefreshToken,
                newToken.TokenHash);

            var initialJti = ValidateJwt(
                initial,
                userId,
                signingKey,
                CreatedAtUtc);

            var rotatedJti = ValidateJwt(
                rotated,
                userId,
                signingKey,
                rotationAtUtc);

            Assert.NotEqual(
                initialJti,
                rotatedJti);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 2. Multiple consecutive rotations
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Maintain_Replacement_Chain()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        await using var provider =
            CreateServiceProvider(
                CreateSigningKey(),
                clock);

        try
        {
            await CreateUserAsync(userId);

            var first = await CreateSessionAsync(
                provider,
                userId);

            var firstRotationAtUtc =
                CreatedAtUtc.AddMinutes(20);

            clock.SetUtcNow(firstRotationAtUtc);

            var second = AssertSuccess(
                await RotateAsync(
                    provider,
                    first.RefreshToken));

            var secondRotationAtUtc =
                CreatedAtUtc.AddMinutes(40);

            clock.SetUtcNow(secondRotationAtUtc);

            var third = AssertSuccess(
                await RotateAsync(
                    provider,
                    second.RefreshToken));

            Assert.Equal(
                first.SessionId,
                second.SessionId);

            Assert.Equal(
                first.SessionId,
                third.SessionId);

            Assert.Equal(
                first.SessionExpiresAtUtc,
                third.SessionExpiresAtUtc);

            Assert.NotEqual(
                first.RefreshToken,
                second.RefreshToken);

            Assert.NotEqual(
                second.RefreshToken,
                third.RefreshToken);

            Assert.NotEqual(
                first.RefreshToken,
                third.RefreshToken);

            await using var db = CreateDbContext();

            var tokens = await GetTokensAsync(
                db,
                first.SessionId);

            Assert.Equal(3, tokens.Count);

            var tokenA = FindToken(
                tokens,
                first.RefreshToken);

            var tokenB = FindToken(
                tokens,
                second.RefreshToken);

            var tokenC = FindToken(
                tokens,
                third.RefreshToken);

            Assert.Equal(
                tokenB.Id,
                tokenA.ReplacedByTokenId);

            Assert.Equal(
                tokenC.Id,
                tokenB.ReplacedByTokenId);

            Assert.Equal(
                firstRotationAtUtc,
                tokenA.ConsumedAtUtc);

            Assert.Equal(
                secondRotationAtUtc,
                tokenB.ConsumedAtUtc);

            Assert.Null(tokenC.ConsumedAtUtc);
            Assert.Null(tokenC.RevokedAtUtc);
            Assert.Null(tokenC.ReplacedByTokenId);

            Assert.All(
                tokens,
                token => Assert.Null(token.RevokedAtUtc));

            var activeToken = Assert.Single(
                tokens,
                x => x.ConsumedAtUtc is null &&
                     x.RevokedAtUtc is null);

            Assert.Equal(
                tokenC.Id,
                activeToken.Id);

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == first.SessionId);

            Assert.Equal(
                secondRotationAtUtc,
                session.LastSeenAtUtc);

            Assert.Equal(
                first.SessionExpiresAtUtc,
                session.AbsoluteExpiresAtUtc);

            Assert.Null(session.RevokedAtUtc);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 3. Refresh token reuse
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Persist_Session_Revocation_On_Reuse()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        await using var provider =
            CreateServiceProvider(
                CreateSigningKey(),
                clock);

        try
        {
            await CreateUserAsync(userId);

            var initial = await CreateSessionAsync(
                provider,
                userId);

            var rotationAtUtc =
                CreatedAtUtc.AddMinutes(20);

            clock.SetUtcNow(rotationAtUtc);

            var rotated = AssertSuccess(
                await RotateAsync(
                    provider,
                    initial.RefreshToken));

            var reuseAtUtc =
                rotationAtUtc.AddMinutes(1);

            clock.SetUtcNow(reuseAtUtc);

            var reuseResult = await RotateAsync(
                provider,
                initial.RefreshToken);

            AssertFailure(
                reuseResult,
                RefreshTokenRotationStatus.ReuseDetected);

            // Even the newest refresh token must now fail.
            var latestResult = await RotateAsync(
                provider,
                rotated.RefreshToken);

            AssertFailure(
                latestResult,
                RefreshTokenRotationStatus.SessionRevoked);

            await using var db = CreateDbContext();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == initial.SessionId);

            Assert.Equal(
                reuseAtUtc,
                session.RevokedAtUtc);

            Assert.Equal(
                "RefreshTokenReuse",
                session.RevocationReason);

            Assert.Equal(
                rotationAtUtc,
                session.LastSeenAtUtc);

            Assert.Equal(
                initial.SessionExpiresAtUtc,
                session.AbsoluteExpiresAtUtc);

            var tokens = await GetTokensAsync(
                db,
                session.Id);

            Assert.Equal(2, tokens.Count);

            var oldToken = FindToken(
                tokens,
                initial.RefreshToken);

            var latestToken = FindToken(
                tokens,
                rotated.RefreshToken);

            Assert.Equal(
                rotationAtUtc,
                oldToken.ConsumedAtUtc);

            Assert.Equal(
                latestToken.Id,
                oldToken.ReplacedByTokenId);

            Assert.Null(latestToken.ConsumedAtUtc);
            Assert.Null(latestToken.ReplacedByTokenId);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 4. Independent sessions
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Not_Revoke_Other_Sessions_On_Reuse()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        await using var provider =
            CreateServiceProvider(
                CreateSigningKey(),
                clock);

        try
        {
            await CreateUserAsync(userId);

            var browser = await CreateSessionAsync(
                provider,
                userId,
                SessionClientType.Web,
                "Browser");

            var mobile = await CreateSessionAsync(
                provider,
                userId,
                SessionClientType.Mobile,
                "Mobile");

            Assert.NotEqual(
                browser.SessionId,
                mobile.SessionId);

            clock.SetUtcNow(
                CreatedAtUtc.AddMinutes(20));

            var rotatedBrowser = AssertSuccess(
                await RotateAsync(
                    provider,
                    browser.RefreshToken));

            var reuseAtUtc =
                CreatedAtUtc.AddMinutes(21);

            clock.SetUtcNow(reuseAtUtc);

            AssertFailure(
                await RotateAsync(
                    provider,
                    browser.RefreshToken),
                RefreshTokenRotationStatus.ReuseDetected);

            AssertFailure(
                await RotateAsync(
                    provider,
                    rotatedBrowser.RefreshToken),
                RefreshTokenRotationStatus.SessionRevoked);

            var rotatedMobile = AssertSuccess(
                await RotateAsync(
                    provider,
                    mobile.RefreshToken));

            Assert.Equal(
                mobile.SessionId,
                rotatedMobile.SessionId);

            await using var db = CreateDbContext();

            var sessions = await db.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == userId)
                .ToListAsync();

            Assert.Equal(2, sessions.Count);

            var browserSession = Assert.Single(
                sessions,
                x => x.Id == browser.SessionId);

            var mobileSession = Assert.Single(
                sessions,
                x => x.Id == mobile.SessionId);

            Assert.Equal(
                reuseAtUtc,
                browserSession.RevokedAtUtc);

            Assert.Equal(
                "RefreshTokenReuse",
                browserSession.RevocationReason);

            Assert.Null(mobileSession.RevokedAtUtc);
            Assert.Null(mobileSession.RevocationReason);

            Assert.Equal(
                reuseAtUtc,
                mobileSession.LastSeenAtUtc);

            var browserTokens = await GetTokensAsync(
                db,
                browser.SessionId);

            var mobileTokens = await GetTokensAsync(
                db,
                mobile.SessionId);

            Assert.Equal(2, browserTokens.Count);
            Assert.Equal(2, mobileTokens.Count);

            var currentMobileToken = FindToken(
                mobileTokens,
                rotatedMobile.RefreshToken);

            Assert.True(
                currentMobileToken.IsActiveAt(reuseAtUtc));

            Assert.True(
                mobileSession.IsActiveAt(reuseAtUtc));

            Assert.False(
                browserSession.IsActiveAt(reuseAtUtc));
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 5. Unknown refresh token
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Reject_Unknown_Token_Without_Mutation()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        await using var provider =
            CreateServiceProvider(
                CreateSigningKey(),
                clock);

        try
        {
            await CreateUserAsync(userId);

            var initial = await CreateSessionAsync(
                provider,
                userId);

            string unknownToken;

            await using (var scope =
                provider.CreateAsyncScope())
            {
                var generator = scope.ServiceProvider
                    .GetRequiredService<IRefreshTokenGenerator>();

                unknownToken = generator.Generate().Token;
            }

            Assert.NotEqual(
                initial.RefreshToken,
                unknownToken);

            clock.SetUtcNow(
                CreatedAtUtc.AddMinutes(20));

            var result = await RotateAsync(
                provider,
                unknownToken);

            AssertFailure(
                result,
                RefreshTokenRotationStatus.InvalidToken);

            await using var db = CreateDbContext();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == initial.SessionId);

            var tokens = await GetTokensAsync(
                db,
                session.Id);

            var token = Assert.Single(tokens);

            Assert.Equal(
                HashToken(initial.RefreshToken),
                token.TokenHash);

            Assert.Equal(
                CreatedAtUtc,
                session.LastSeenAtUtc);

            Assert.Null(session.RevokedAtUtc);
            Assert.Null(token.ConsumedAtUtc);
            Assert.Null(token.RevokedAtUtc);
            Assert.Null(token.ReplacedByTokenId);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 6. Expired refresh token
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Reject_Expired_RefreshToken()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        await using var provider =
            CreateServiceProvider(
                CreateSigningKey(),
                clock);

        try
        {
            await CreateUserAsync(userId);

            var initial = await CreateSessionAsync(
                provider,
                userId);

            // Exact expiration boundary.
            clock.SetUtcNow(
                initial.RefreshTokenExpiresAtUtc);

            var result = await RotateAsync(
                provider,
                initial.RefreshToken);

            AssertFailure(
                result,
                RefreshTokenRotationStatus.TokenExpired);

            await using var db = CreateDbContext();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == initial.SessionId);

            var tokens = await GetTokensAsync(
                db,
                session.Id);

            var token = Assert.Single(tokens);

            Assert.True(
                session.IsActiveAt(
                    initial.RefreshTokenExpiresAtUtc));

            Assert.False(
                token.IsActiveAt(
                    initial.RefreshTokenExpiresAtUtc));

            Assert.Equal(
                CreatedAtUtc,
                session.LastSeenAtUtc);

            Assert.Null(session.RevokedAtUtc);
            Assert.Null(token.ConsumedAtUtc);
            Assert.Null(token.RevokedAtUtc);
            Assert.Null(token.ReplacedByTokenId);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 7. Absolute session expiration
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Respect_Absolute_Session_Expiration()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        var signingKey = CreateSigningKey();

        await using var provider =
            CreateServiceProvider(
                signingKey,
                clock);

        try
        {
            await CreateUserAsync(userId);

            var initial = await CreateSessionAsync(
                provider,
                userId);

            var absoluteExpiration =
                initial.SessionExpiresAtUtc;

            // Day 29: before the first token expires.
            clock.SetUtcNow(
                CreatedAtUtc.AddDays(29));

            var second = AssertSuccess(
                await RotateAsync(
                    provider,
                    initial.RefreshToken));

            // Day 58: before the second token expires.
            clock.SetUtcNow(
                CreatedAtUtc.AddDays(58));

            var third = AssertSuccess(
                await RotateAsync(
                    provider,
                    second.RefreshToken));

            // Day 87: new token must be capped at day 90.
            clock.SetUtcNow(
                CreatedAtUtc.AddDays(87));

            var fourth = AssertSuccess(
                await RotateAsync(
                    provider,
                    third.RefreshToken));

            Assert.Equal(
                absoluteExpiration,
                fourth.RefreshTokenExpiresAtUtc);

            Assert.Equal(
                absoluteExpiration,
                fourth.SessionExpiresAtUtc);

            // Only five minutes remain in the session.
            var finalRotationAtUtc =
                absoluteExpiration.AddMinutes(-5);

            clock.SetUtcNow(finalRotationAtUtc);

            var fifth = AssertSuccess(
                await RotateAsync(
                    provider,
                    fourth.RefreshToken));

            Assert.Equal(
                absoluteExpiration,
                fifth.AccessTokenExpiresAtUtc);

            Assert.Equal(
                absoluteExpiration,
                fifth.RefreshTokenExpiresAtUtc);

            Assert.Equal(
                absoluteExpiration,
                fifth.SessionExpiresAtUtc);

            ValidateJwt(
                fifth,
                userId,
                signingKey,
                finalRotationAtUtc);

            // Exact absolute expiration boundary.
            clock.SetUtcNow(absoluteExpiration);

            var expiredResult = await RotateAsync(
                provider,
                fifth.RefreshToken);

            AssertFailure(
                expiredResult,
                RefreshTokenRotationStatus.SessionExpired);

            await using var db = CreateDbContext();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == initial.SessionId);

            Assert.Equal(
                absoluteExpiration,
                session.AbsoluteExpiresAtUtc);

            Assert.Equal(
                finalRotationAtUtc,
                session.LastSeenAtUtc);

            Assert.False(
                session.IsActiveAt(absoluteExpiration));

            Assert.Null(session.RevokedAtUtc);

            var tokens = await GetTokensAsync(
                db,
                session.Id);

            Assert.Equal(5, tokens.Count);

            Assert.All(
                tokens,
                token => Assert.True(
                    token.ExpiresAtUtc <= absoluteExpiration));

            Assert.Equal(
                4,
                tokens.Count(x =>
                    x.ConsumedAtUtc is not null));

            var lastToken = FindToken(
                tokens,
                fifth.RefreshToken);

            Assert.Equal(
                absoluteExpiration,
                lastToken.ExpiresAtUtc);

            Assert.Null(lastToken.ConsumedAtUtc);
            Assert.Null(lastToken.ReplacedByTokenId);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // 8. Concurrent rotation
    // -------------------------------------------------

    [Fact]
    public async Task RotateAsync_Should_Allow_Only_One_Concurrent_Success()
    {
        var userId = Guid.NewGuid();

        var clock = new TestTimeProvider(CreatedAtUtc);

        await using var provider =
            CreateServiceProvider(
                CreateSigningKey(),
                clock);

        try
        {
            await CreateUserAsync(userId);

            var initial = await CreateSessionAsync(
                provider,
                userId);

            var rotationAtUtc =
                CreatedAtUtc.AddMinutes(20);

            clock.SetUtcNow(rotationAtUtc);

            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(30));

            var startGate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            var firstReady = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            var secondReady = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<RefreshTokenRotationResult> ExecuteAsync(
                TaskCompletionSource<bool> ready)
            {
                await using var scope =
                    provider.CreateAsyncScope();

                var service = scope.ServiceProvider
                    .GetRequiredService<IRefreshTokenRotationService>();

                ready.TrySetResult(true);

                await startGate.Task.WaitAsync(cts.Token);

                return await service.RotateAsync(
                    initial.RefreshToken,
                    cts.Token);
            }

            var firstTask = ExecuteAsync(firstReady);

            var secondTask = ExecuteAsync(secondReady);

            try
            {
                await Task.WhenAll(
                    firstReady.Task,
                    secondReady.Task)
                    .WaitAsync(cts.Token);

                startGate.TrySetResult(true);
            }
            finally
            {
                startGate.TrySetResult(true);
            }

            var results = await Task.WhenAll(
                firstTask,
                secondTask);

            var successful = Assert.Single(
                results,
                x => x.Status ==
                     RefreshTokenRotationStatus.Success);

            var rejected = Assert.Single(
                results,
                x => x.Status ==
                     RefreshTokenRotationStatus.ReuseDetected);

            var winningTokens = AssertSuccess(successful);

            AssertFailure(
                rejected,
                RefreshTokenRotationStatus.ReuseDetected);

            await using var db = CreateDbContext();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == initial.SessionId);

            Assert.Equal(
                rotationAtUtc,
                session.RevokedAtUtc);

            Assert.Equal(
                "RefreshTokenReuse",
                session.RevocationReason);

            Assert.Equal(
                rotationAtUtc,
                session.LastSeenAtUtc);

            Assert.Equal(
                initial.SessionExpiresAtUtc,
                session.AbsoluteExpiresAtUtc);

            var tokens = await GetTokensAsync(
                db,
                session.Id);

            Assert.Equal(2, tokens.Count);

            var originalToken = FindToken(
                tokens,
                initial.RefreshToken);

            var replacementToken = FindToken(
                tokens,
                winningTokens.RefreshToken);

            Assert.Equal(
                rotationAtUtc,
                originalToken.ConsumedAtUtc);

            Assert.Equal(
                replacementToken.Id,
                originalToken.ReplacedByTokenId);

            Assert.Null(replacementToken.ConsumedAtUtc);
            Assert.Null(replacementToken.ReplacedByTokenId);

            // The winning token is also unusable because
            // reuse detection has revoked the session.
            AssertFailure(
                await RotateAsync(
                    provider,
                    winningTokens.RefreshToken),
                RefreshTokenRotationStatus.SessionRevoked);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    // -------------------------------------------------
    // Service provider
    // -------------------------------------------------

    private static ServiceProvider CreateServiceProvider(
        string signingKey,
        TestTimeProvider clock)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Jwt:Issuer"] = Issuer,

                    ["Jwt:Audience"] = Audience,

                    ["Jwt:SigningKey"] = signingKey,

                    ["Jwt:AccessTokenExpirationMinutes"] = "15",

                    ["Session:RefreshTokenExpirationDays"] = "30",

                    ["Session:AbsoluteSessionExpirationDays"] = "90"
                })
            .Build();

        var services = new ServiceCollection();

        services.AddLogging();

        services.AddSingleton<TimeProvider>(clock);

        services.AddScoped<IdentityDbContext>(
            _ => CreateDbContext());

        services.AddJwtInfrastructure(configuration);

        services.AddSessionInfrastructure(configuration);

        return services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });
    }

    // -------------------------------------------------
    // Session and rotation helpers
    // -------------------------------------------------

    private static async Task<SessionCreationResult>
        CreateSessionAsync(
            ServiceProvider provider,
            Guid userId,
            SessionClientType clientType =
                SessionClientType.Web,
            string? deviceName = "Integration Test")
    {
        await using var scope =
            provider.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<ISessionCreationService>();

        return await service.CreateAsync(
            userId,
            clientType,
            deviceName);
    }

    private static async Task<RefreshTokenRotationResult>
        RotateAsync(
            ServiceProvider provider,
            string refreshToken,
            CancellationToken cancellationToken = default)
    {
        await using var scope =
            provider.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<IRefreshTokenRotationService>();

        return await service.RotateAsync(
            refreshToken,
            cancellationToken);
    }

    // -------------------------------------------------
    // Database helpers
    // -------------------------------------------------

    private static IdentityDbContext CreateDbContext()
    {
        return new IdentityDbContext(
            IdentityTestDatabase.CreateOptions());
    }

    private static async Task CreateUserAsync(Guid userId)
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
    }

    private static async Task<List<RefreshToken>>
        GetTokensAsync(
            IdentityDbContext db,
            Guid sessionId)
    {
        return await db.RefreshTokens
            .AsNoTracking()
            .Where(x => x.SessionId == sessionId)
            .ToListAsync();
    }

    private static RefreshToken FindToken(
        IEnumerable<RefreshToken> tokens,
        string rawToken)
    {
        var expectedHash = HashToken(rawToken);

        return Assert.Single(
            tokens,
            x => x.TokenHash == expectedHash);
    }

    private static async Task CleanupUserAsync(Guid userId)
    {
        await using var db = CreateDbContext();

        var sessionIds = await db.UserSessions
            .Where(x => x.UserId == userId)
            .Select(x => x.Id)
            .ToListAsync();

        // Delete oldest tokens first to respect
        // the self-referencing replacement foreign key.
        while (true)
        {
            var tokens = await db.RefreshTokens
                .AsNoTracking()
                .Where(x =>
                    sessionIds.Contains(x.SessionId))
                .ToListAsync();

            if (tokens.Count == 0)
            {
                break;
            }

            var referencedIds = tokens
                .Where(x =>
                    x.ReplacedByTokenId.HasValue)
                .Select(x =>
                    x.ReplacedByTokenId!.Value)
                .ToHashSet();

            var deletableIds = tokens
                .Where(x =>
                    !referencedIds.Contains(x.Id))
                .Select(x => x.Id)
                .ToList();

            if (deletableIds.Count == 0)
            {
                throw new InvalidOperationException(
                    "Cannot clean up a cyclic token chain.");
            }

            await db.RefreshTokens
                .Where(x =>
                    deletableIds.Contains(x.Id))
                .ExecuteDeleteAsync();
        }

        await db.UserSessions
            .Where(x => x.UserId == userId)
            .ExecuteDeleteAsync();

        await db.Users
            .Where(x => x.Id == userId)
            .ExecuteDeleteAsync();
    }

    // -------------------------------------------------
    // Cryptographic helpers
    // -------------------------------------------------

    private static string CreateSigningKey()
    {
        return Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(token)))
            .ToLowerInvariant();
    }

    // -------------------------------------------------
    // JWT validation
    // -------------------------------------------------

    private static Guid ValidateJwt(
        SessionCreationResult tokens,
        Guid userId,
        string signingKey,
        DateTime expectedIssuedAtUtc)
    {
        var handler = new JwtSecurityTokenHandler
        {
            MapInboundClaims = false
        };

        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,

            ValidIssuer = Issuer,

            ValidateAudience = true,

            ValidAudience = Audience,

            ValidateIssuerSigningKey = true,

            IssuerSigningKey = new SymmetricSecurityKey(
                Convert.FromBase64String(signingKey)),

            RequireSignedTokens = true,

            RequireExpirationTime = true,

            ValidateLifetime = true,

            ValidAlgorithms = new[]
            {
                SecurityAlgorithms.HmacSha256
            },

            ClockSkew = TimeSpan.Zero,

            LifetimeValidator =
                (notBefore, expires, _, _) =>
                    notBefore.HasValue &&
                    expires.HasValue &&
                    notBefore.Value <= expectedIssuedAtUtc &&
                    expires.Value > expectedIssuedAtUtc
        };

        var principal = handler.ValidateToken(
            tokens.AccessToken,
            parameters,
            out var validatedToken);

        var jwt = Assert.IsType<JwtSecurityToken>(
            validatedToken);

        Assert.Equal(
            userId.ToString(),
            principal.FindFirst("sub")?.Value);

        Assert.Equal(
            tokens.SessionId.ToString(),
            principal.FindFirst("sid")?.Value);

        Assert.True(Guid.TryParse(
            principal.FindFirst("jti")?.Value,
            out var jti));

        Assert.NotEqual(Guid.Empty, jti);

        Assert.Equal(
            SecurityAlgorithms.HmacSha256,
            jwt.Header.Alg);

        Assert.Equal(
            expectedIssuedAtUtc,
            jwt.ValidFrom);

        Assert.Equal(
            tokens.AccessTokenExpiresAtUtc,
            jwt.ValidTo);

        Assert.Equal(
            new DateTimeOffset(expectedIssuedAtUtc)
                .ToUnixTimeSeconds()
                .ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            principal.FindFirst("iat")?.Value);

        return jti;
    }

    // -------------------------------------------------
    // Assertion helpers
    // -------------------------------------------------

    private static SessionCreationResult AssertSuccess(
        RefreshTokenRotationResult result)
    {
        Assert.True(result.Succeeded);

        Assert.Equal(
            RefreshTokenRotationStatus.Success,
            result.Status);

        return Assert.IsType<SessionCreationResult>(
            result.Tokens);
    }

    private static void AssertFailure(
        RefreshTokenRotationResult result,
        RefreshTokenRotationStatus expectedStatus)
    {
        Assert.False(result.Succeeded);

        Assert.Equal(
            expectedStatus,
            result.Status);

        Assert.Null(result.Tokens);
    }

    // -------------------------------------------------
    // Controllable time provider
    // -------------------------------------------------

    private sealed class TestTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public TestTimeProvider(DateTime nowUtc)
        {
            SetUtcNow(nowUtc);
        }

        public void SetUtcNow(DateTime nowUtc)
        {
            if (nowUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException(
                    "Time must be UTC.",
                    nameof(nowUtc));
            }

            _utcNow = new DateTimeOffset(nowUtc);
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }
    }
}