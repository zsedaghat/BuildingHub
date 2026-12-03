using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using BuildingHub.Identity.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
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
public sealed class SessionCreationServiceTests
{
    private const string Issuer =
        "BuildingHub.Identity.Tests";

    private const string Audience =
        "BuildingHub.Api.Tests";

    private static IdentityDbContext CreateDbContext()
    {
        return new IdentityDbContext(
            IdentityTestDatabase.CreateOptions());
    }

    private static ServiceProvider CreateServiceProvider(
        string signingKey,
        DateTime nowUtc)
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

        services.AddSingleton<TimeProvider>(
            new FixedTimeProvider(
                new DateTimeOffset(nowUtc)));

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

    private static async Task CleanupUserAsync(Guid userId)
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

    private static DateTime GetUtcNow()
    {
        return DateTimeOffset
            .FromUnixTimeSeconds(
                DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            .UtcDateTime;
    }

    [Fact]
    public async Task CreateAsync_Should_Persist_Session_And_Return_Valid_Tokens()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var nowUtc = GetUtcNow();

        var signingKey = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        await using var provider =
            CreateServiceProvider(signingKey, nowUtc);

        try
        {
            await CreateUserAsync(userId);

            SessionCreationResult result;

            // Act
            await using (var scope =
                provider.CreateAsyncScope())
            {
                var service = scope.ServiceProvider
                    .GetRequiredService<ISessionCreationService>();

                result = await service.CreateAsync(
                    userId,
                    SessionClientType.Web,
                    "Integration Test Browser");
            }

            // Assert: persisted entities
            await using var verifyDb = CreateDbContext();

            var savedSession = await verifyDb.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == result.SessionId);

            var savedToken = await verifyDb.RefreshTokens
                .AsNoTracking()
                .SingleAsync(x =>
                    x.SessionId == result.SessionId);

            Assert.Equal(userId, savedSession.UserId);

            Assert.Equal(
                SessionClientType.Web,
                savedSession.ClientType);

            Assert.Equal(
                "Integration Test Browser",
                savedSession.DeviceName);

            Assert.Equal(
                nowUtc,
                savedSession.CreatedAtUtc);

            Assert.Equal(
                nowUtc,
                savedSession.LastSeenAtUtc);

            Assert.Equal(
                nowUtc,
                savedToken.CreatedAtUtc);

            Assert.Equal(
                nowUtc.AddDays(90),
                savedSession.AbsoluteExpiresAtUtc);

            Assert.Equal(
                nowUtc.AddDays(30),
                savedToken.ExpiresAtUtc);

            Assert.Equal(
                savedSession.AbsoluteExpiresAtUtc,
                result.SessionExpiresAtUtc);

            Assert.Equal(
                savedToken.ExpiresAtUtc,
                result.RefreshTokenExpiresAtUtc);

            Assert.Equal(
                nowUtc.AddMinutes(15),
                result.AccessTokenExpiresAtUtc);

            Assert.Null(savedSession.RevokedAtUtc);
            Assert.Null(savedToken.ConsumedAtUtc);
            Assert.Null(savedToken.RevokedAtUtc);
            Assert.Null(savedToken.ReplacedByTokenId);

            // Assert: raw refresh token and stored hash
            Assert.Equal(43, result.RefreshToken.Length);

            Assert.Matches(
                @"^[A-Za-z0-9_-]{43}$",
                result.RefreshToken);

            var expectedHash = Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(
                            result.RefreshToken)))
                .ToLowerInvariant();

            Assert.Equal(
                expectedHash,
                savedToken.TokenHash);

            Assert.NotEqual(
                result.RefreshToken,
                savedToken.TokenHash);

            // Assert: real JWT signature and claims
            var tokenHandler = new JwtSecurityTokenHandler
            {
                MapInboundClaims = false
            };

            var validationParameters =
                new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = Issuer,

                    ValidateAudience = true,
                    ValidAudience = Audience,

                    ValidateIssuerSigningKey = true,

                    IssuerSigningKey =
                        new SymmetricSecurityKey(
                            Convert.FromBase64String(
                                signingKey)),

                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ValidateLifetime = true,

                    ValidAlgorithms = new[]
                    {
                        SecurityAlgorithms.HmacSha256
                    },

                    ClockSkew = TimeSpan.Zero
                };

            var principal = tokenHandler.ValidateToken(
                result.AccessToken,
                validationParameters,
                out var validatedToken);

            var jwt = Assert.IsType<JwtSecurityToken>(
                validatedToken);

            Assert.Equal(
                userId.ToString(),
                principal.FindFirst("sub")?.Value);

            Assert.Equal(
                result.SessionId.ToString(),
                principal.FindFirst("sid")?.Value);

            Assert.True(Guid.TryParse(
                principal.FindFirst("jti")?.Value,
                out var jti));

            Assert.NotEqual(Guid.Empty, jti);

            Assert.Equal(
                SecurityAlgorithms.HmacSha256,
                jwt.Header.Alg);

            Assert.Equal(
                result.AccessTokenExpiresAtUtc,
                jwt.ValidTo);

            Assert.Equal(nowUtc, jwt.ValidFrom);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    [Fact]
    public async Task CreateAsync_Should_Create_Independent_Sessions_For_Same_User()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var nowUtc = GetUtcNow();

        var signingKey = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        await using var provider =
            CreateServiceProvider(signingKey, nowUtc);

        try
        {
            await CreateUserAsync(userId);

            SessionCreationResult firstResult;
            SessionCreationResult secondResult;

            // Act: first login
            await using (var scope =
                provider.CreateAsyncScope())
            {
                var service = scope.ServiceProvider
                    .GetRequiredService<ISessionCreationService>();

                firstResult = await service.CreateAsync(
                    userId,
                    SessionClientType.Web,
                    "Browser");
            }

            // Act: second login
            await using (var scope =
                provider.CreateAsyncScope())
            {
                var service = scope.ServiceProvider
                    .GetRequiredService<ISessionCreationService>();

                secondResult = await service.CreateAsync(
                    userId,
                    SessionClientType.Mobile,
                    "Mobile");
            }

            // Assert
            Assert.NotEqual(
                firstResult.SessionId,
                secondResult.SessionId);

            Assert.NotEqual(
                firstResult.AccessToken,
                secondResult.AccessToken);

            Assert.NotEqual(
                firstResult.RefreshToken,
                secondResult.RefreshToken);

            await using var verifyDb = CreateDbContext();

            var sessions = await verifyDb.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == userId)
                .ToListAsync();

            Assert.Equal(2, sessions.Count);

            var firstSession = Assert.Single(
                sessions,
                x => x.Id == firstResult.SessionId);

            var secondSession = Assert.Single(
                sessions,
                x => x.Id == secondResult.SessionId);

            Assert.Equal(
                SessionClientType.Web,
                firstSession.ClientType);

            Assert.Equal(
                SessionClientType.Mobile,
                secondSession.ClientType);

            Assert.Equal(
                "Browser",
                firstSession.DeviceName);

            Assert.Equal(
                "Mobile",
                secondSession.DeviceName);

            var sessionIds = sessions
                .Select(x => x.Id)
                .ToList();

            var refreshTokens =
                await verifyDb.RefreshTokens
                    .AsNoTracking()
                    .Where(x =>
                        sessionIds.Contains(x.SessionId))
                    .ToListAsync();

            Assert.Equal(2, refreshTokens.Count);

            var firstToken = Assert.Single(
                refreshTokens,
                x => x.SessionId == firstSession.Id);

            var secondToken = Assert.Single(
                refreshTokens,
                x => x.SessionId == secondSession.Id);

            Assert.NotEqual(
                firstToken.TokenHash,
                secondToken.TokenHash);

            Assert.Null(firstSession.RevokedAtUtc);
            Assert.Null(secondSession.RevokedAtUtc);

            Assert.Null(firstToken.RevokedAtUtc);
            Assert.Null(secondToken.RevokedAtUtc);

            Assert.Null(firstToken.ConsumedAtUtc);
            Assert.Null(secondToken.ConsumedAtUtc);
        }
        finally
        {
            await CleanupUserAsync(userId);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }
    }
}