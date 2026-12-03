using BuildingHub.Api.Contracts.Authentication;
using BuildingHub.Api.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

namespace BuildingHub.Api.IntegrationTests.Authentication;

public sealed class VerifyLoginOtpApiTests
    : IClassFixture<BuildingHubApiFactory>,
      IAsyncLifetime
{
    private const string RequestEndpoint =
        "/api/auth/otp/request";

    private const string VerifyEndpoint =
        "/api/auth/otp/verify";

    private readonly BuildingHubApiFactory _factory;

    private readonly HttpClient _client;

    private readonly HashSet<string> _testPhones = new();

    private readonly HashSet<Guid> _challengeIds = new();

    public VerifyLoginOtpApiTests(
        BuildingHubApiFactory factory)
    {
        _factory = factory;

        _client = factory.CreateHttpsClient();
    }



    [Fact]
    public async Task Refresh_RacingWithLogout_ShouldNeverLeaveActiveRefreshToken()
    {
        // Arrange
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var login = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        // Start Refresh and Logout concurrently.
        var refreshTask = _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(login.RefreshToken));

        var logoutTask = SendAuthenticatedRequestAsync(
            HttpMethod.Post,
            "/api/auth/logout",
            login.AccessToken);

        await Task.WhenAll(refreshTask, logoutTask);

        using var refreshResponse = await refreshTask;
        using var logoutResponse = await logoutTask;

        // Logout must succeed.
        Assert.Equal(
            HttpStatusCode.NoContent,
            logoutResponse.StatusCode);

        // Refresh can either win before Logout or lose after Logout.
        Assert.True(
            refreshResponse.StatusCode == HttpStatusCode.OK ||
            refreshResponse.StatusCode == HttpStatusCode.Unauthorized,
            $"Unexpected refresh status: {refreshResponse.StatusCode}");

        // Verify final database state.
        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == login.SessionId);

        Assert.NotNull(session.RevokedAtUtc);

        var refreshTokens = await db.RefreshTokens
            .AsNoTracking()
            .Where(x => x.SessionId == login.SessionId)
            .ToListAsync();

        Assert.NotEmpty(refreshTokens);

        // No refresh token may remain active.
        Assert.All(
            refreshTokens,
            token => Assert.NotNull(token.RevokedAtUtc));

        // The original access token must also be rejected.
        using var authResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Get,
            "/_dev/auth-check",
            login.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            authResponse.StatusCode);
    }


    [Fact]
    public async Task Logout_ShouldRejectRefreshTokenFromRevokedSession()
    {
        // Arrange
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var login = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        // Act: Logout
        using var logoutResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Post,
            "/api/auth/logout",
            login.AccessToken);

        Assert.Equal(
            HttpStatusCode.NoContent,
            logoutResponse.StatusCode);

        // Act: Try to refresh using the old refresh token.
        using var refreshResponse = await _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(login.RefreshToken));

        // Assert
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            refreshResponse.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == login.SessionId);

        Assert.NotNull(session.RevokedAtUtc);

        var refreshToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(x => x.SessionId == login.SessionId);

        Assert.NotNull(refreshToken.RevokedAtUtc);
    }


    [Fact]
    public async Task Logout_Repeatedly_ShouldRemainIdempotent()
    {
        // Arrange
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var login = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        // First logout
        using var firstResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Post,
            "/api/auth/logout",
            login.AccessToken);

        Assert.Equal(
            HttpStatusCode.NoContent,
            firstResponse.StatusCode);

        // Second HTTP logout with the same access token.
        // The token has already been invalidated.
        using var secondResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Post,
            "/api/auth/logout",
            login.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            secondResponse.StatusCode);

        // Verify application service idempotency directly.
        using var scope = _factory.Services.CreateScope();

        var revocationService = scope.ServiceProvider
            .GetRequiredService<ISessionRevocationService>();

        var repeatedResult = await revocationService.LogoutAsync(
            login.UserId,
            login.SessionId);

        Assert.True(repeatedResult);

        // Verify that the original state remains intact.
        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == login.SessionId);

        Assert.NotNull(session.RevokedAtUtc);
        Assert.Equal("UserLogout", session.RevocationReason);

        var refreshToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(x => x.SessionId == login.SessionId);

        Assert.NotNull(refreshToken.RevokedAtUtc);
    }



    [Fact]
    public async Task VerifyOtp_AfterSessionRevocation_ShouldRejectPreviouslyIssuedAccessToken()
    {
        // Arrange: Login and obtain a valid access token.
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var login = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        // Assert: Token works before session revocation.
        using (var initialRequest = new HttpRequestMessage(
            HttpMethod.Get,
            "/_dev/auth-check"))
        {
            initialRequest.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    login.AccessToken);

            using var initialResponse =
                await _client.SendAsync(initialRequest);

            Assert.Equal(
                HttpStatusCode.OK,
                initialResponse.StatusCode);
        }

        // Act: Revoke the session in the database.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var session = await db.UserSessions
                .SingleAsync(x => x.Id == login.SessionId);

            session.Revoke(
                DateTime.UtcNow,
                "UserLogout");

            await db.SaveChangesAsync();
        }

        // Assert: The same JWT must now be rejected.
        using var revokedRequest = new HttpRequestMessage(
            HttpMethod.Get,
            "/_dev/auth-check");

        revokedRequest.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                login.AccessToken);

        using var revokedResponse =
            await _client.SendAsync(revokedRequest);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            revokedResponse.StatusCode);
    }

    // -------------------------------------------------
    // Logout: current session only
    // -------------------------------------------------

    [Fact]
    public async Task Logout_ShouldRevokeCurrentSessionOnly()
    {
        // Arrange: create two sessions for the same user.
        var phone = await CreateUniquePhoneAsync();

        var webChallenge = await RequestOtpAsync(phone);
        var webLogin = await LoginAsync(
            webChallenge.ChallengeId,
            webChallenge.Code,
            clientType: 1,
            deviceName: "Web Browser");

        var mobileChallenge = await CreateChallengeAsync(phone);
        var mobileLogin = await LoginAsync(
            mobileChallenge.ChallengeId,
            mobileChallenge.Code,
            clientType: 2,
            deviceName: "Mobile App");

        Assert.Equal(webLogin.UserId, mobileLogin.UserId);

        // Act: logout only the web session.
        using var logoutResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Post,
            "/api/auth/logout",
            webLogin.AccessToken);

        Assert.Equal(
            HttpStatusCode.NoContent,
            logoutResponse.StatusCode);

        // Assert: only the web session and its refresh tokens are revoked.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var webSession = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == webLogin.SessionId);

            var mobileSession = await db.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.Id == mobileLogin.SessionId);

            Assert.NotNull(webSession.RevokedAtUtc);
            Assert.Equal("UserLogout", webSession.RevocationReason);
            Assert.Null(mobileSession.RevokedAtUtc);

            var webTokens = await db.RefreshTokens
                .AsNoTracking()
                .Where(x => x.SessionId == webLogin.SessionId)
                .ToListAsync();

            var mobileTokens = await db.RefreshTokens
                .AsNoTracking()
                .Where(x => x.SessionId == mobileLogin.SessionId)
                .ToListAsync();

            Assert.NotEmpty(webTokens);
            Assert.NotEmpty(mobileTokens);

            Assert.All(
                webTokens,
                token => Assert.NotNull(token.RevokedAtUtc));

            Assert.All(
                mobileTokens,
                token => Assert.Null(token.RevokedAtUtc));
        }

        // The revoked web access token must fail.
        using var webAuthResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Get,
            "/_dev/auth-check",
            webLogin.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            webAuthResponse.StatusCode);

        // The other device must remain authenticated.
        using var mobileAuthResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Get,
            "/_dev/auth-check",
            mobileLogin.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            mobileAuthResponse.StatusCode);
    }

    // -------------------------------------------------
    // Logout all sessions
    // -------------------------------------------------

    [Fact]
    public async Task LogoutAll_ShouldRevokeAllUserSessions()
    {
        // Arrange: create two sessions for the same user.
        var phone = await CreateUniquePhoneAsync();

        var webChallenge = await RequestOtpAsync(phone);
        var webLogin = await LoginAsync(
            webChallenge.ChallengeId,
            webChallenge.Code,
            clientType: 1,
            deviceName: "Web Browser");

        var mobileChallenge = await CreateChallengeAsync(phone);
        var mobileLogin = await LoginAsync(
            mobileChallenge.ChallengeId,
            mobileChallenge.Code,
            clientType: 2,
            deviceName: "Mobile App");

        Assert.Equal(webLogin.UserId, mobileLogin.UserId);

        // Act: revoke all sessions belonging to the authenticated user.
        using var logoutResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Post,
            "/api/auth/logout-all",
            webLogin.AccessToken);

        Assert.Equal(
            HttpStatusCode.NoContent,
            logoutResponse.StatusCode);

        // Assert: every session and every associated refresh token is revoked.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var sessions = await db.UserSessions
                .AsNoTracking()
                .Where(x => x.UserId == webLogin.UserId)
                .ToListAsync();

            Assert.Equal(2, sessions.Count);

            Assert.All(
                sessions,
                session =>
                {
                    Assert.NotNull(session.RevokedAtUtc);
                    Assert.Equal(
                        "UserLogoutAll",
                        session.RevocationReason);
                });

            var sessionIds = sessions
                .Select(x => x.Id)
                .ToArray();

            var refreshTokens = await db.RefreshTokens
                .AsNoTracking()
                .Where(x => sessionIds.Contains(x.SessionId))
                .ToListAsync();

            Assert.Equal(2, refreshTokens.Count);

            Assert.All(
                refreshTokens,
                token => Assert.NotNull(token.RevokedAtUtc));
        }

        // Neither previously issued access token may be used again.
        using var webAuthResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Get,
            "/_dev/auth-check",
            webLogin.AccessToken);

        using var mobileAuthResponse = await SendAuthenticatedRequestAsync(
            HttpMethod.Get,
            "/_dev/auth-check",
            mobileLogin.AccessToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            webAuthResponse.StatusCode);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            mobileAuthResponse.StatusCode);
    }

    // -------------------------------------------------
    // Logout requires authentication
    // -------------------------------------------------

    [Theory]
    [InlineData("/api/auth/logout")]
    [InlineData("/api/auth/logout-all")]
    public async Task Logout_WithoutAuthentication_ShouldReturnUnauthorized(
        string endpoint)
    {
        using var response = await _client.PostAsync(
            endpoint,
            content: null);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }



    // -------------------------------------------------
    // 1. New account
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_ForNewUser_ShouldCreateAccount()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var result = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        Assert.True(result.IsNewlyCreated);

        Assert.NotEqual(Guid.Empty, result.UserId);

        Assert.NotEqual(Guid.Empty, result.SessionId);

        Assert.False(
            string.IsNullOrWhiteSpace(result.AccessToken));

        Assert.Matches(
            "^[A-Za-z0-9_-]{43}$",
            result.RefreshToken);

        Assert.Equal("Bearer", result.TokenType);

        Assert.True(
            result.AccessTokenExpiresAtUtc >
            DateTime.UtcNow);

        Assert.True(
            result.RefreshTokenExpiresAtUtc >
            result.AccessTokenExpiresAtUtc);

        Assert.True(
            result.SessionExpiresAtUtc >=
            result.RefreshTokenExpiresAtUtc);

        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var user = await db.Users
            .AsNoTracking()
            .SingleAsync(x => x.Id == result.UserId);

        Assert.Equal(phone, user.PhoneNumber);

        Assert.True(user.PhoneNumberConfirmed);
    }

    // -------------------------------------------------
    // 2. Existing account
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_ForExistingUser_ShouldReuseAccount()
    {
        var phone = await CreateUniquePhoneAsync();

        var firstChallenge =
            await RequestOtpAsync(phone);

        var firstLogin = await LoginAsync(
            firstChallenge.ChallengeId,
            firstChallenge.Code);

        var secondChallenge =
            await CreateChallengeAsync(phone);

        var secondLogin = await LoginAsync(
            secondChallenge.ChallengeId,
            secondChallenge.Code);

        Assert.True(firstLogin.IsNewlyCreated);

        Assert.False(secondLogin.IsNewlyCreated);

        Assert.Equal(
            firstLogin.UserId,
            secondLogin.UserId);

        Assert.NotEqual(
            firstLogin.SessionId,
            secondLogin.SessionId);

        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var userCount = await db.Users
            .CountAsync(x => x.PhoneNumber == phone);

        Assert.Equal(1, userCount);
    }

    // -------------------------------------------------
    // 3. Persist session
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_ShouldPersistSession()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var result = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code,
            clientType: 1,
            deviceName: "Integration Test Browser");

        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x => x.Id == result.SessionId);

        Assert.Equal(result.UserId, session.UserId);

        Assert.Equal(
            SessionClientType.Web,
            session.ClientType);

        Assert.Equal(
            "Integration Test Browser",
            session.DeviceName);

        Assert.Null(session.RevokedAtUtc);

        Assert.Null(session.RevocationReason);

        Assert.Equal(
            session.CreatedAtUtc,
            session.LastSeenAtUtc);

        Assert.True(
            session.IsActiveAt(DateTime.UtcNow));

        Assert.Equal(
            TimeSpan.FromDays(90),
            session.AbsoluteExpiresAtUtc -
            session.CreatedAtUtc);

        AssertUtcClose(
            result.SessionExpiresAtUtc,
            session.AbsoluteExpiresAtUtc);
    }

    // -------------------------------------------------
    // 4. Persist refresh token hash
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_ShouldPersistRefreshTokenHash()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var result = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var token = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(x =>
                x.SessionId == result.SessionId);

        var expectedHash = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    result.RefreshToken)))
            .ToLowerInvariant();

        Assert.Equal(
            expectedHash,
            token.TokenHash);

        Assert.NotEqual(
            result.RefreshToken,
            token.TokenHash);

        Assert.Matches(
            "^[a-f0-9]{64}$",
            token.TokenHash);

        Assert.Null(token.ConsumedAtUtc);

        Assert.Null(token.RevokedAtUtc);

        Assert.Null(token.ReplacedByTokenId);

        Assert.Equal(
            TimeSpan.FromDays(30),
            token.ExpiresAtUtc -
            token.CreatedAtUtc);

        AssertUtcClose(
            result.RefreshTokenExpiresAtUtc,
            token.ExpiresAtUtc);

        Assert.True(
            token.IsActiveAt(DateTime.UtcNow));
    }

    // -------------------------------------------------
    // 5. Consume OTP
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_ShouldConsumeChallenge()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        var persisted = await GetChallengeAsync(
            challenge.ChallengeId);

        Assert.Equal(
            OtpChallengeStatus.Consumed,
            persisted.Status);

        Assert.Equal(1, persisted.AttemptCount);

        Assert.NotNull(persisted.ConsumedAtUtc);
    }

    // -------------------------------------------------
    // 6. Incorrect OTP
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_WithWrongCode_ShouldReturnUnauthorized()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var wrongCode =
            challenge.Code == "000000"
                ? "111111"
                : "000000";

        using var response = await VerifyAsync(
            challenge.ChallengeId,
            wrongCode);

        await AssertAuthenticationFailureAsync(response);

        var persisted = await GetChallengeAsync(
            challenge.ChallengeId);

        Assert.Equal(1, persisted.AttemptCount);

        Assert.Equal(
            OtpChallengeStatus.Active,
            persisted.Status);

        Assert.Null(persisted.ConsumedAtUtc);

        await AssertNoAccountAsync(phone);
    }

    // -------------------------------------------------
    // 7. Expired OTP
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_WithExpiredChallenge_ShouldReturnUnauthorized()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await CreateChallengeAsync(
            phone,
            expired: true);

        using var response = await VerifyAsync(
            challenge.ChallengeId,
            challenge.Code);

        await AssertAuthenticationFailureAsync(response);

        await AssertChallengeNotConsumedAsync(
            challenge.ChallengeId);

        await AssertNoAccountAsync(phone);
    }

    // -------------------------------------------------
    // 8. Reused OTP
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_WithConsumedChallenge_ShouldReturnUnauthorized()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var firstLogin = await LoginAsync(
            challenge.ChallengeId,
            challenge.Code);

        using var response = await VerifyAsync(
            challenge.ChallengeId,
            challenge.Code);

        await AssertAuthenticationFailureAsync(response);

        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var sessionCount = await db.UserSessions
            .CountAsync(x =>
                x.UserId == firstLogin.UserId);

        Assert.Equal(1, sessionCount);

        var persisted = await GetChallengeAsync(
            challenge.ChallengeId);

        Assert.Equal(1, persisted.AttemptCount);
    }

    // -------------------------------------------------
    // 9. Unknown challenge
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_WithUnknownChallenge_ShouldReturnUnauthorized()
    {
        using var response = await VerifyAsync(
            Guid.NewGuid(),
            "123456");

        await AssertAuthenticationFailureAsync(response);
    }

    // -------------------------------------------------
    // 10. Empty challenge ID
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_WithEmptyChallengeId_ShouldReturnBadRequest()
    {
        using var response = await VerifyAsync(
            Guid.Empty,
            "123456");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    // -------------------------------------------------
    // 11-13. Invalid client type
    // -------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-1)]
    public async Task VerifyOtp_WithInvalidClientType_ShouldReturnBadRequest(
        int clientType)
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        using var response = await VerifyAsync(
            challenge.ChallengeId,
            challenge.Code,
            clientType);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);

        await AssertChallengeNotConsumedAsync(
            challenge.ChallengeId);

        await AssertNoAccountAsync(phone);
    }

    // -------------------------------------------------
    // 14. Invalid device name
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_WithLongDeviceName_ShouldReturnBadRequest()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        using var response = await VerifyAsync(
            challenge.ChallengeId,
            challenge.Code,
            clientType: 1,
            deviceName: new string('A', 101));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);

        await AssertChallengeNotConsumedAsync(
            challenge.ChallengeId);

        await AssertNoAccountAsync(phone);
    }

    // -------------------------------------------------
    // 15-19. Invalid OTP format
    // -------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("ABCDEF")]
    public async Task VerifyOtp_WithInvalidCodeFormat_ShouldReturnBadRequest(
        string? code)
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        using var response =
            await _client.PostAsJsonAsync(
                VerifyEndpoint,
                new
                {
                    ChallengeId = challenge.ChallengeId,
                    Code = code,
                    ClientType = 1
                });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);

        await AssertChallengeNotConsumedAsync(
            challenge.ChallengeId);

        await AssertNoAccountAsync(phone);
    }

    // -------------------------------------------------
    // 20. Independent web and mobile sessions
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_ForWebAndMobile_ShouldCreateIndependentSessions()
    {
        var phone = await CreateUniquePhoneAsync();

        var webChallenge =
            await RequestOtpAsync(phone);

        var webLogin = await LoginAsync(
            webChallenge.ChallengeId,
            webChallenge.Code,
            clientType: 1,
            deviceName: "Web Browser");

        var mobileChallenge =
            await CreateChallengeAsync(phone);

        var mobileLogin = await LoginAsync(
            mobileChallenge.ChallengeId,
            mobileChallenge.Code,
            clientType: 2,
            deviceName: "Mobile App");

        Assert.Equal(
            webLogin.UserId,
            mobileLogin.UserId);

        Assert.NotEqual(
            webLogin.SessionId,
            mobileLogin.SessionId);

        Assert.NotEqual(
            webLogin.AccessToken,
            mobileLogin.AccessToken);

        Assert.NotEqual(
            webLogin.RefreshToken,
            mobileLogin.RefreshToken);

        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var sessions = await db.UserSessions
            .AsNoTracking()
            .Where(x => x.UserId == webLogin.UserId)
            .ToListAsync();

        Assert.Equal(2, sessions.Count);

        var webSession = Assert.Single(
            sessions.Where(x =>
                x.ClientType == SessionClientType.Web));

        var mobileSession = Assert.Single(
            sessions.Where(x =>
                x.ClientType == SessionClientType.Mobile));

        Assert.Equal(
            webLogin.SessionId,
            webSession.Id);

        Assert.Equal(
            mobileLogin.SessionId,
            mobileSession.Id);

        Assert.Null(webSession.RevokedAtUtc);

        Assert.Null(mobileSession.RevokedAtUtc);
    }

    // -------------------------------------------------
    // 21. Concurrent verification
    // -------------------------------------------------

    [Fact]
    public async Task VerifyOtp_Concurrently_ShouldAllowOnlyOneSuccessfulLogin()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var firstTask = VerifyAsync(
            challenge.ChallengeId,
            challenge.Code);

        var secondTask = VerifyAsync(
            challenge.ChallengeId,
            challenge.Code);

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

            await AssertAuthenticationFailureAsync(
                rejected);

            var result = await successful.Content
                .ReadFromJsonAsync<VerifyLoginOtpResponse>();

            Assert.NotNull(result);

            using var scope =
                _factory.Services.CreateScope();

            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            Assert.Equal(
                1,
                await db.Users.CountAsync(x =>
                    x.PhoneNumber == phone));

            Assert.Equal(
                1,
                await db.UserSessions.CountAsync(x =>
                    x.UserId == result.UserId));

            Assert.Equal(
                1,
                await db.RefreshTokens.CountAsync(x =>
                    x.SessionId == result.SessionId));

            var persisted = await GetChallengeAsync(
                challenge.ChallengeId);

            Assert.Equal(
                OtpChallengeStatus.Consumed,
                persisted.Status);

            Assert.Equal(1, persisted.AttemptCount);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }


    private async Task<HttpResponseMessage> SendAuthenticatedRequestAsync(
        HttpMethod method,
        string endpoint,
        string accessToken)
    {
        using var request = new HttpRequestMessage(
            method,
            endpoint);

        request.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                accessToken);

        return await _client.SendAsync(request);
    }

    // =================================================
    // HTTP helpers
    // =================================================

    private async Task<(Guid ChallengeId, string Code)>
        RequestOtpAsync(string phone)
    {
        using var response =
            await _client.PostAsJsonAsync(
                RequestEndpoint,
                new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var result = await response.Content
            .ReadFromJsonAsync<RequestLoginOtpResponse>();

        Assert.NotNull(result);

        Assert.True(result.Accepted);

        Assert.NotNull(result.ChallengeId);

        var challengeId = result.ChallengeId.Value;

        Assert.NotEqual(Guid.Empty, challengeId);

        _challengeIds.Add(challengeId);

        var code =
            _factory.SmsSender.GetLatestCode(phone);

        Assert.Matches("^[0-9]{6}$", code);

        return (challengeId, code);
    }

    private Task<HttpResponseMessage> VerifyAsync(
        Guid challengeId,
        string code,
        int clientType = 1,
        string? deviceName = null)
    {
        return _client.PostAsJsonAsync(
            VerifyEndpoint,
            new VerifyLoginOtpRequest(
                challengeId,
                code,
                clientType,
                deviceName));
    }

    private async Task<VerifyLoginOtpResponse> LoginAsync(
        Guid challengeId,
        string code,
        int clientType = 1,
        string? deviceName = null)
    {
        using var response = await VerifyAsync(
            challengeId,
            code,
            clientType,
            deviceName);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var result = await response.Content
            .ReadFromJsonAsync<VerifyLoginOtpResponse>();

        Assert.NotNull(result);

        Assert.NotEqual(Guid.Empty, result.UserId);

        Assert.NotEqual(Guid.Empty, result.SessionId);

        return result;
    }

    // =================================================
    // Database helpers
    // =================================================

    private async Task<(Guid ChallengeId, string Code)>
        CreateChallengeAsync(
            string phone,
            bool expired = false)
    {
        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var otpCodeService = scope.ServiceProvider
            .GetRequiredService<IOtpCodeService>();

        var challengeId = Guid.NewGuid();

        const string code = "123456";

        var hmac = otpCodeService.ComputeHmac(
            challengeId,
            phone,
            code);

        var createdAtUtc = expired
            ? DateTime.UtcNow.AddMinutes(-10)
            : DateTime.UtcNow;

        var challenge = PhoneOtpChallenge.Create(
            challengeId,
            phone,
            "Login",
            hmac,
            createdAtUtc);

        // Avoid overlapping active login challenges.
        await db.PhoneOtpChallenges
            .Where(x =>
                x.PhoneE164 == phone &&
                x.Purpose == "Login" &&
                x.Status == OtpChallengeStatus.Active)
            .ExecuteDeleteAsync();

        db.PhoneOtpChallenges.Add(challenge);

        _challengeIds.Add(challengeId);

        await db.SaveChangesAsync();

        return (challengeId, code);
    }

    private async Task<PhoneOtpChallenge>
        GetChallengeAsync(Guid challengeId)
    {
        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        return await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);
    }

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

            var userExists = await db.Users
                .AnyAsync(x => x.PhoneNumber == phone);

            if (userExists)
                continue;

            var challengeExists =
                await db.PhoneOtpChallenges
                    .AnyAsync(x => x.PhoneE164 == phone);

            if (challengeExists)
                continue;

            _testPhones.Add(phone);

            return phone;
        }
    }

    // =================================================
    // Assertion helpers
    // =================================================

    private async Task AssertNoAccountAsync(string phone)
    {
        using var scope =
            _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        Assert.False(
            await db.Users.AnyAsync(x =>
                x.PhoneNumber == phone));
    }

    private async Task AssertChallengeNotConsumedAsync(
        Guid challengeId)
    {
        var challenge =
            await GetChallengeAsync(challengeId);

        Assert.Equal(
            OtpChallengeStatus.Active,
            challenge.Status);

        Assert.Equal(0, challenge.AttemptCount);

        Assert.Null(challenge.ConsumedAtUtc);
    }

    private static async Task AssertAuthenticationFailureAsync(
        HttpResponseMessage response)
    {
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        var problem = await response.Content
            .ReadFromJsonAsync<
                Microsoft.AspNetCore.Mvc.ProblemDetails>();

        Assert.NotNull(problem);

        Assert.Equal(401, problem.Status);

        Assert.Equal(
            "Authentication failed",
            problem.Title);

        Assert.Equal(
            "The verification code is invalid or expired.",
            problem.Detail);
    }

    private static void AssertUtcClose(
        DateTime expected,
        DateTime actual)
    {
        Assert.InRange(
            Math.Abs((expected - actual).Ticks),
            0L,
            9L);
    }

    // =================================================
    // Lifecycle and cleanup
    // =================================================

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
            {
                return;
            }

            var expectedConfiguration =
                new ApiTestConfiguration();

            ApiTestDatabase.EnsureSafeConnections(
                _factory.Services,
                expectedConfiguration.ConnectionString);

            using var scope =
                _factory.Services.CreateScope();

            var db = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var phones = _testPhones.ToArray();

            var challengeIds = _challengeIds.ToArray();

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
                .Where(x =>
                    sessionIds.Contains(x.SessionId))
                .ExecuteDeleteAsync();

            await db.UserSessions
                .Where(x => userIds.Contains(x.UserId))
                .ExecuteDeleteAsync();

            await db.PhoneOtpChallenges
                .Where(x =>
                    challengeIds.Contains(x.Id))
                .ExecuteDeleteAsync();

            await db.Users
                .Where(x => userIds.Contains(x.Id))
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
        finally
        {
            _factory.SmsSender.Clear();

            _client.Dispose();
        }
    }
}