
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BuildingHub.Api.Contracts.Authentication;
using BuildingHub.Api.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingHub.Api.IntegrationTests.Authentication;

public sealed class RefreshTokenApiTests
    : IClassFixture<BuildingHubApiFactory>,
      IAsyncLifetime
{
    private const string RequestEndpoint =
        "/api/auth/otp/request";

    private const string VerifyEndpoint =
        "/api/auth/otp/verify";

    private const string RefreshEndpoint =
        "/api/auth/refresh";

    private readonly BuildingHubApiFactory _factory;
    private readonly HttpClient _client;

    private readonly HashSet<string> _testPhones = new();
    private readonly HashSet<Guid> _challengeIds = new();

    public RefreshTokenApiTests(
        BuildingHubApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateHttpsClient();
    }

    // ================================================
    // 1. Successful rotation
    // ================================================

    [Fact]
    public async Task Refresh_WithValidToken_ShouldRotateAndPersistReplacement()
    {
        var phone = await CreateUniquePhoneAsync();

        var login = await LoginAsync(phone);

        string oldHash;

        using (var scope = _factory.Services.CreateScope())
        {
            var generator = scope.ServiceProvider
                .GetRequiredService<IRefreshTokenGenerator>();

            oldHash = generator.Hash(login.RefreshToken);
        }

        using var response = await RefreshAsync(
            login.RefreshToken);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var result = await response.Content
            .ReadFromJsonAsync<RefreshTokenResponse>();

        Assert.NotNull(result);

        Assert.Equal(
            login.SessionId,
            result.SessionId);

        Assert.NotEqual(
            login.AccessToken,
            result.AccessToken);

        Assert.NotEqual(
            login.RefreshToken,
            result.RefreshToken);

        Assert.Matches(
            "^[A-Za-z0-9_-]{43}$",
            result.RefreshToken);

        Assert.Equal(
            "Bearer",
            result.TokenType);

        Assert.True(
            result.AccessTokenExpiresAtUtc > DateTime.UtcNow);

        Assert.True(
            result.RefreshTokenExpiresAtUtc > DateTime.UtcNow);

        Assert.True(
            result.SessionExpiresAtUtc >=
            result.RefreshTokenExpiresAtUtc);

        using var dbScope =
            _factory.Services.CreateScope();

        var db = dbScope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var oldToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(x => x.TokenHash == oldHash);

        var generator2 = dbScope.ServiceProvider
            .GetRequiredService<IRefreshTokenGenerator>();

        var newHash = generator2.Hash(result.RefreshToken);

        var newToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(x => x.TokenHash == newHash);

        Assert.NotNull(oldToken.ConsumedAtUtc);

        Assert.Equal(
            newToken.Id,
            oldToken.ReplacedByTokenId);

        Assert.Equal(
            login.SessionId,
            newToken.SessionId);

        Assert.Null(newToken.ConsumedAtUtc);
        Assert.Null(newToken.RevokedAtUtc);

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == login.SessionId);

        Assert.Null(session.RevokedAtUtc);

        Assert.True(
            session.LastSeenAtUtc >=
            oldToken.ConsumedAtUtc.Value);
    }

    // ================================================
    // 2. Invalid token format
    // ================================================

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("abc.def.ghi")]
    [InlineData("123456789012345678901234567890123456789012")]
    public async Task Refresh_WithInvalidFormat_ShouldReturnBadRequest(
        string token)
    {
        using var response = await RefreshAsync(token);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    // ================================================
    // 3. Unknown token
    // ================================================

    [Fact]
    public async Task Refresh_WithUnknownToken_ShouldReturnUnauthorized()
    {
        var unknownToken = CreateRandomToken();

        using var response = await RefreshAsync(
            unknownToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // ================================================
    // 4. Refresh token reuse
    // ================================================

    [Fact]
    public async Task Refresh_WithConsumedToken_ShouldRevokeSession()
    {
        var phone = await CreateUniquePhoneAsync();

        var login = await LoginAsync(phone);

        using var firstResponse = await RefreshAsync(
            login.RefreshToken);

        Assert.Equal(
            HttpStatusCode.OK,
            firstResponse.StatusCode);

        using var secondResponse = await RefreshAsync(
            login.RefreshToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            secondResponse.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == login.SessionId);

        Assert.NotNull(session.RevokedAtUtc);

        Assert.Equal(
            "RefreshTokenReuse",
            session.RevocationReason);
    }

    // ================================================
    // 5. Concurrent refresh requests
    // ================================================

    [Fact]
    public async Task Refresh_Concurrently_ShouldAllowOnlyOneRotation()
    {
        var phone = await CreateUniquePhoneAsync();

        var login = await LoginAsync(phone);

        var firstTask = RefreshAsync(
            login.RefreshToken);

        var secondTask = RefreshAsync(
            login.RefreshToken);

        var responses = await Task.WhenAll(
            firstTask,
            secondTask);

        try
        {
            var successful = Assert.Single(
                responses.Where(x =>
                    x.StatusCode == HttpStatusCode.OK));

            var rejected = Assert.Single(
                responses.Where(x =>
                    x.StatusCode ==
                    HttpStatusCode.Unauthorized));

            var result = await successful.Content
                .ReadFromJsonAsync<RefreshTokenResponse>();

            Assert.NotNull(result);

            Assert.Equal(
                login.SessionId,
                result.SessionId);

            using var scope =
                _factory.Services.CreateScope();

            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var session = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == login.SessionId);

            Assert.NotNull(session.RevokedAtUtc);

            Assert.Equal(
                "RefreshTokenReuse",
                session.RevocationReason);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }

    // ================================================
    // HTTP helpers
    // ================================================

    private Task<HttpResponseMessage> RefreshAsync(
        string refreshToken)
    {
        return _client.PostAsJsonAsync(
            RefreshEndpoint,
            new RefreshTokenRequest(refreshToken));
    }

    private async Task<VerifyLoginOtpResponse> LoginAsync(
        string phone)
    {
        using var requestResponse =
            await _client.PostAsJsonAsync(
                RequestEndpoint,
                new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.OK,
            requestResponse.StatusCode);

        var requestResult =
            await requestResponse.Content
                .ReadFromJsonAsync<RequestLoginOtpResponse>();

        Assert.NotNull(requestResult);
        Assert.NotNull(requestResult.ChallengeId);

        var challengeId = requestResult.ChallengeId.Value;

        _challengeIds.Add(challengeId);

        var code = _factory.SmsSender
            .GetLatestCode(phone);

        Assert.Matches("^[0-9]{6}$", code);

        using var verifyResponse =
            await _client.PostAsJsonAsync(
                VerifyEndpoint,
                new VerifyLoginOtpRequest(
                    challengeId,
                    code,
                    1,
                    "Refresh Token Integration Test"));

        Assert.Equal(
            HttpStatusCode.OK,
            verifyResponse.StatusCode);

        var result = await verifyResponse.Content
            .ReadFromJsonAsync<VerifyLoginOtpResponse>();

        Assert.NotNull(result);

        Assert.NotEqual(Guid.Empty, result.UserId);
        Assert.NotEqual(Guid.Empty, result.SessionId);

        return result;
    }

    // ================================================
    // Test data helpers
    // ================================================

    private async Task<string> CreateUniquePhoneAsync()
    {
        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        while (true)
        {
            var number =
                RandomNumberGenerator.GetInt32(
                    100_000_000,
                    1_000_000_000);

            var phone = $"+989{number}";

            if (_testPhones.Contains(phone))
                continue;

            if (await db.Users.AnyAsync(
                    x => x.PhoneNumber == phone))
                continue;

            if (await db.PhoneOtpChallenges.AnyAsync(
                    x => x.PhoneE164 == phone))
                continue;

            _testPhones.Add(phone);

            return phone;
        }
    }

    private static string CreateRandomToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);

        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    // ================================================
    // Lifecycle and cleanup
    // ================================================

    public Task InitializeAsync()
    {
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_testPhones.Count == 0 &&
                _challengeIds.Count == 0)
                return;

            var configuration = new ApiTestConfiguration();

            ApiTestDatabase.EnsureSafeConnections(
                _factory.Services,
                configuration.ConnectionString);

            using var scope =
                _factory.Services.CreateScope();

            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var phones = _testPhones.ToArray();
            var challenges = _challengeIds.ToArray();

            await using var transaction =
                await db.Database.BeginTransactionAsync();

            var userIds = await db.Users
                .Where(x =>
                    x.PhoneNumber != null &&
                    phones.Contains(x.PhoneNumber))
                .Select(x => x.Id)
                .ToArrayAsync();

            var sessionIds = await db.UserSessions
                .Where(x => userIds.Contains(x.UserId))
                .Select(x => x.Id)
                .ToArrayAsync();

            await db.RefreshTokens
                .Where(x => sessionIds.Contains(x.SessionId))
                .ExecuteDeleteAsync();

            await db.UserSessions
                .Where(x => userIds.Contains(x.UserId))
                .ExecuteDeleteAsync();

            await db.PhoneOtpChallenges
                .Where(x => challenges.Contains(x.Id))
                .ExecuteDeleteAsync();

            await db.Users
                .Where(x => userIds.Contains(x.Id))
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
        finally
        {
            _client.Dispose();
        }
    }
}
