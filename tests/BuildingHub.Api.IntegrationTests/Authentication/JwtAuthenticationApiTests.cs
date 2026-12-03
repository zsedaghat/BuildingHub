using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingHub.Api.Contracts.Authentication;
using BuildingHub.Api.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BuildingHub.Api.IntegrationTests.Authentication;

public sealed class JwtAuthenticationApiTests
    : IClassFixture<BuildingHubApiFactory>,
      IAsyncLifetime
{
    private const string ProtectedEndpoint =
        "/_dev/auth-check";

    private const string RequestEndpoint =
        "/api/auth/otp/request";

    private const string VerifyEndpoint =
        "/api/auth/otp/verify";

    private readonly BuildingHubApiFactory _factory;

    private readonly HttpClient _client;

    private readonly HashSet<string> _testPhones = new();

    private readonly HashSet<Guid> _challengeIds = new();

    private readonly HashSet<Guid> _userIds = new();

    public JwtAuthenticationApiTests(
        BuildingHubApiFactory factory)
    {
        _factory = factory;

        _client = factory.CreateHttpsClient();
    }

    // =================================================
    // 1. Real access token
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithRealAccessToken_ShouldReturnOk()
    {
        var login = await LoginAsync();

        using var response = await SendProtectedRequestAsync(
            login.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var result = await response.Content
            .ReadFromJsonAsync<AuthCheckResponse>();

        Assert.NotNull(result);

        Assert.Equal(
            login.UserId.ToString(),
            result.UserId);

        Assert.Equal(
            login.SessionId.ToString(),
            result.SessionId);
    }

    // =================================================
    // 2. Real token claims and signature
    // =================================================

    [Fact]
    public async Task AccessToken_ShouldContainExpectedClaims()
    {
        var login = await LoginAsync();

        var options = GetJwtOptions();

        var handler = new JwtSecurityTokenHandler
        {
            MapInboundClaims = false
        };

        var validationParameters =
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = options.Issuer,

                ValidateAudience = true,
                ValidAudience = options.Audience,

                ValidateIssuerSigningKey = true,

                IssuerSigningKey =
                    new SymmetricSecurityKey(
                        Convert.FromBase64String(
                            options.SigningKey)),

                RequireSignedTokens = true,

                RequireExpirationTime = true,

                ValidateLifetime = true,

                ValidAlgorithms = new[]
                {
                    SecurityAlgorithms.HmacSha256
                },

                ClockSkew = TimeSpan.Zero
            };

        var principal = handler.ValidateToken(
            login.AccessToken,
            validationParameters,
            out var validatedToken);

        var jwt = Assert.IsType<JwtSecurityToken>(
            validatedToken);

        Assert.Equal(
            SecurityAlgorithms.HmacSha256,
            jwt.Header.Alg);

        Assert.Equal(
            options.Issuer,
            jwt.Issuer);

        Assert.Equal(
            options.Audience,
            Assert.Single(jwt.Audiences));

        Assert.Equal(
            login.UserId.ToString(),
            principal.FindFirst("sub")?.Value);

        Assert.Equal(
            login.SessionId.ToString(),
            principal.FindFirst("sid")?.Value);

        var jti = principal.FindFirst("jti")?.Value;

        Assert.True(
            Guid.TryParse(jti, out var tokenId));

        Assert.NotEqual(Guid.Empty, tokenId);

        var iatClaim =
            principal.FindFirst("iat")?.Value;

        Assert.NotNull(iatClaim);

        Assert.True(
            long.TryParse(
                iatClaim,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var issuedAtSeconds));

        var issuedAt = DateTimeOffset
            .FromUnixTimeSeconds(issuedAtSeconds)
            .UtcDateTime;

        Assert.Equal(
            issuedAt,
            jwt.ValidFrom);

        Assert.Equal(
            TimeSpan.FromMinutes(
                options.AccessTokenExpirationMinutes),
            jwt.ValidTo - issuedAt);

        Assert.Equal(
            login.AccessTokenExpiresAtUtc,
            jwt.ValidTo);

        Assert.Null(
            principal.FindFirst("tenantId"));

        Assert.Null(
            principal.FindFirst("buildingId"));

        Assert.Null(
            principal.FindFirst("role"));

        Assert.Null(
            principal.FindFirst("permission"));
    }

    // =================================================
    // 3. Missing token
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithoutToken_ShouldReturnUnauthorized()
    {
        using var response =
            await SendProtectedRequestAsync();

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 4. Malformed token
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithMalformedToken_ShouldReturnUnauthorized()
    {
        using var response =
            await SendProtectedRequestAsync(
                "invalid.jwt.token");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 5. Invalid signature
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithInvalidSignature_ShouldReturnUnauthorized()
    {
        var token = CreateSignedToken(
            signingKey:
                RandomNumberGenerator.GetBytes(32));

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 6. Invalid issuer
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithInvalidIssuer_ShouldReturnUnauthorized()
    {
        var token = CreateSignedToken(
            issuer: "Untrusted.Issuer");

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 7. Invalid audience
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithInvalidAudience_ShouldReturnUnauthorized()
    {
        var token = CreateSignedToken(
            audience: "Untrusted.Audience");

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 8. Expired token
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithExpiredToken_ShouldReturnUnauthorized()
    {
        var now = DateTime.UtcNow;

        var token = CreateSignedToken(
            notBefore: now.AddMinutes(-20),
            expires: now.AddSeconds(-5));

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 9. Token not yet valid
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithFutureNotBefore_ShouldReturnUnauthorized()
    {
        var now = DateTime.UtcNow;

        var token = CreateSignedToken(
            notBefore: now.AddMinutes(5),
            expires: now.AddMinutes(20));

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 10. Tampered payload
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithTamperedPayload_ShouldReturnUnauthorized()
    {
        var login = await LoginAsync();

        var parts = login.AccessToken.Split('.');

        Assert.Equal(3, parts.Length);

        var payloadBytes =
            Base64UrlEncoder.DecodeBytes(parts[1]);

        var payload = JsonNode
            .Parse(payloadBytes)!
            .AsObject();

        payload["sub"] =
            Guid.NewGuid().ToString();

        var modifiedPayload =
            Base64UrlEncoder.Encode(
                JsonSerializer.SerializeToUtf8Bytes(
                    payload));

        // Keep the original signature.
        var tamperedToken =
            $"{parts[0]}.{modifiedPayload}.{parts[2]}";

        using var response =
            await SendProtectedRequestAsync(
                tamperedToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 11. Unsigned token
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithUnsignedToken_ShouldReturnUnauthorized()
    {
        var options = GetJwtOptions();

        var now = DateTime.UtcNow;

        var jwt = new JwtSecurityToken(
            issuer: options.Issuer,
            audience: options.Audience,
            claims: CreateClaims(now),
            notBefore: now.AddSeconds(-10),
            expires: now.AddMinutes(15),
            signingCredentials: null);

        var token = new JwtSecurityTokenHandler()
            .WriteToken(jwt);

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 12. Unsupported signing algorithm
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithUnsupportedAlgorithm_ShouldReturnUnauthorized()
    {
        var options = GetJwtOptions();

        var keyBytes = Convert.FromBase64String(
            options.SigningKey);

        // HS384 requires a key of at least 48 bytes.
        // Preserve the configured key bytes and pad
        // with zeros for the HMAC algorithm test.
        var hs384Key = new byte[
            Math.Max(48, keyBytes.Length)];

        keyBytes.CopyTo(hs384Key, 0);

        var token = CreateSignedToken(
            signingKey: hs384Key,
            algorithm: SecurityAlgorithms.HmacSha384);

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 13. Missing expiration
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithoutExpiration_ShouldReturnUnauthorized()
    {
        var options = GetJwtOptions();

        var now = DateTime.UtcNow;

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(
                Convert.FromBase64String(
                    options.SigningKey)),
            SecurityAlgorithms.HmacSha256);

        var jwt = new JwtSecurityToken(
            issuer: options.Issuer,
            audience: options.Audience,
            claims: CreateClaims(now),
            notBefore: now.AddSeconds(-10),
            expires: null,
            signingCredentials: credentials);

        var token = new JwtSecurityTokenHandler()
            .WriteToken(jwt);

        var parsedToken =
            new JwtSecurityTokenHandler()
                .ReadJwtToken(token);

        Assert.False(
            parsedToken.Payload.ContainsKey("exp"));

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 14. Refresh token used as bearer token
    // =================================================

    [Fact]
    public async Task ProtectedEndpoint_WithRefreshToken_ShouldReturnUnauthorized()
    {
        var login = await LoginAsync();

        using var response =
            await SendProtectedRequestAsync(
                login.RefreshToken);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    // =================================================
    // 15. Authentication error disclosure
    // =================================================

    [Fact]
    public async Task InvalidToken_ShouldNotExposeValidationDetails()
    {
        var token = CreateSignedToken(
            issuer: "Untrusted.Issuer");

        using var response =
            await SendProtectedRequestAsync(token);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        var challenge = Assert.Single(
            response.Headers.WwwAuthenticate);

        Assert.Equal(
            "Bearer",
            challenge.Scheme);

        Assert.True(
            string.IsNullOrWhiteSpace(
                challenge.Parameter));

        var body = await response.Content
            .ReadAsStringAsync();

        Assert.False(
            body.Contains(
                "Untrusted.Issuer",
                StringComparison.OrdinalIgnoreCase));

        Assert.False(
            body.Contains(
                "SecurityTokenInvalidIssuerException",
                StringComparison.OrdinalIgnoreCase));

        Assert.False(
            body.Contains(
                "IDX10205",
                StringComparison.OrdinalIgnoreCase));
    }

    // =================================================
    // HTTP helpers
    // =================================================

    private async Task<HttpResponseMessage>
        SendProtectedRequestAsync(
            string? token = null)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            ProtectedEndpoint);

        if (token is not null)
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue(
                    "Bearer",
                    token);
        }

        return await _client.SendAsync(request);
    }

    private async Task<VerifyLoginOtpResponse>
        LoginAsync()
    {
        var phone = await CreateUniquePhoneAsync();

        using var requestResponse =
            await _client.PostAsJsonAsync(
                RequestEndpoint,
                new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.OK,
            requestResponse.StatusCode);

        var challenge = await requestResponse.Content
            .ReadFromJsonAsync<RequestLoginOtpResponse>();

        Assert.NotNull(challenge);

        Assert.True(challenge.Accepted);

        Assert.NotNull(challenge.ChallengeId);

        var challengeId =
            challenge.ChallengeId.Value;

        Assert.NotEqual(Guid.Empty, challengeId);

        _challengeIds.Add(challengeId);

        var code =
            _factory.SmsSender.GetLatestCode(phone);

        using var verifyResponse =
            await _client.PostAsJsonAsync(
                VerifyEndpoint,
                new VerifyLoginOtpRequest(
                    challengeId,
                    code,
                    1,
                    "JWT Integration Test"));

        Assert.Equal(
            HttpStatusCode.OK,
            verifyResponse.StatusCode);

        var login = await verifyResponse.Content
            .ReadFromJsonAsync<VerifyLoginOtpResponse>();

        Assert.NotNull(login);

        Assert.NotEqual(Guid.Empty, login.UserId);

        _userIds.Add(login.UserId);

        Assert.True(login.IsNewlyCreated);

        Assert.NotEqual(Guid.Empty, login.SessionId);

        Assert.False(
            string.IsNullOrWhiteSpace(
                login.AccessToken));

        Assert.False(
            string.IsNullOrWhiteSpace(
                login.RefreshToken));

        return login;
    }

    // =================================================
    // JWT helpers
    // =================================================

    private JwtOptions GetJwtOptions()
    {
        return _factory.Services
            .GetRequiredService<IOptions<JwtOptions>>()
            .Value;
    }

    private string CreateSignedToken(
        string? issuer = null,
        string? audience = null,
        byte[]? signingKey = null,
        DateTime? notBefore = null,
        DateTime? expires = null,
        string algorithm =
            SecurityAlgorithms.HmacSha256)
    {
        var options = GetJwtOptions();

        var now = DateTime.UtcNow;

        var keyBytes = signingKey ??
            Convert.FromBase64String(
                options.SigningKey);

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            algorithm);

        var jwt = new JwtSecurityToken(
            issuer: issuer ?? options.Issuer,
            audience: audience ?? options.Audience,
            claims: CreateClaims(now),
            notBefore:
                notBefore ?? now.AddSeconds(-10),
            expires:
                expires ?? now.AddMinutes(15),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler()
            .WriteToken(jwt);
    }

    private static Claim[] CreateClaims(
        DateTime nowUtc)
    {
        var issuedAt = new DateTimeOffset(
            nowUtc).ToUnixTimeSeconds();

        return new[]
        {
            new Claim(
                JwtRegisteredClaimNames.Sub,
                Guid.NewGuid().ToString()),

            new Claim(
                JwtRegisteredClaimNames.Jti,
                Guid.NewGuid().ToString()),

            new Claim(
                "sid",
                Guid.NewGuid().ToString()),

            new Claim(
                JwtRegisteredClaimNames.Iat,
                issuedAt.ToString(
                    CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };
    }

    // =================================================
    // Database helpers
    // =================================================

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
            {
                continue;
            }

            if (await db.PhoneOtpChallenges.AnyAsync(
                    x => x.PhoneE164 == phone))
            {
                continue;
            }

            _testPhones.Add(phone);

            return phone;
        }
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
                _challengeIds.Count == 0 &&
                _userIds.Count == 0)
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

            var knownUserIds = _userIds.ToArray();

            await using var transaction =
                await db.Database.BeginTransactionAsync();

            var userIds = await db.Users
                .Where(x =>
                    knownUserIds.Contains(x.Id) ||
                    (x.PhoneNumber != null &&
                     phones.Contains(x.PhoneNumber)))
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
                .Where(x =>
                    userIds.Contains(x.UserId))
                .ExecuteDeleteAsync();

            await db.PhoneOtpChallenges
                .Where(x =>
                    challengeIds.Contains(x.Id) ||
                    (phones.Contains(x.PhoneE164) &&
                     x.Purpose == "Login"))
                .ExecuteDeleteAsync();

            await db.Users
                .Where(x =>
                    userIds.Contains(x.Id))
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
        finally
        {
            _factory.SmsSender.Clear();

            _client.Dispose();
        }
    }

    private sealed record AuthCheckResponse(
        string? UserId,
        string? SessionId);
}