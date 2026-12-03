using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildingHub.Api.Contracts.Authentication;
using BuildingHub.Api.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildingHub.Api.IntegrationTests.Authentication;

public sealed class AuthenticationSecurityApiTests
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

    // =================================================
    // Constructor
    // =================================================

    public AuthenticationSecurityApiTests(
        BuildingHubApiFactory factory)
    {
        _factory = factory;

        _client = factory.CreateHttpsClient();
    }

    // =================================================
    // 1-2. Malformed JSON
    // =================================================

    [Theory]
    [InlineData(RequestEndpoint)]
    [InlineData(VerifyEndpoint)]
    public async Task AuthenticationEndpoint_WithMalformedJson_ShouldReturnBadRequest(
        string endpoint)
    {
        using var content = new StringContent(
            "{\"invalid\":",
            Encoding.UTF8,
            "application/json");

        using var response = await _client.PostAsync(
            endpoint,
            content);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    // =================================================
    // 3-4. Empty request body
    // =================================================

    [Theory]
    [InlineData(RequestEndpoint)]
    [InlineData(VerifyEndpoint)]
    public async Task AuthenticationEndpoint_WithEmptyBody_ShouldReturnBadRequest(
        string endpoint)
    {
        using var content = new StringContent(
            string.Empty,
            Encoding.UTF8,
            "application/json");

        using var response = await _client.PostAsync(
            endpoint,
            content);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    // =================================================
    // 5-6. Unsupported content type
    // =================================================

    [Theory]
    [InlineData(RequestEndpoint)]
    [InlineData(VerifyEndpoint)]
    public async Task AuthenticationEndpoint_WithUnsupportedContentType_ShouldReturn415(
        string endpoint)
    {
        using var content = new StringContent(
            "invalid request body",
            Encoding.UTF8,
            "text/plain");

        using var response = await _client.PostAsync(
            endpoint,
            content);

        Assert.Equal(
            HttpStatusCode.UnsupportedMediaType,
            response.StatusCode);
    }

    // =================================================
    // 7. OTP request response must not be cached
    // =================================================

    [Fact]
    public async Task RequestOtp_Response_ShouldNotBeCached()
    {
        var phone = await CreateUniquePhoneAsync();

        using var response = await _client.PostAsJsonAsync(
            RequestEndpoint,
            new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        AssertNoStore(response);
    }

    // =================================================
    // 8. Login response must not be cached
    // =================================================

    [Fact]
    public async Task VerifyOtp_SuccessfulResponse_ShouldNotBeCached()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        using var response = await VerifyOtpAsync(
            challenge.ChallengeId,
            challenge.Code);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        AssertNoStore(response);
    }

    // =================================================
    // 9. Failed login response must not be cached
    // =================================================

    [Fact]
    public async Task VerifyOtp_FailedResponse_ShouldNotBeCached()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        var wrongCode =
            challenge.Code == "000000"
                ? "111111"
                : "000000";

        using var response = await VerifyOtpAsync(
            challenge.ChallengeId,
            wrongCode);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        AssertNoStore(response);
    }

    // =================================================
    // 10. OTP must not appear in HTTP response
    // =================================================

    [Fact]
    public async Task RequestOtp_Response_ShouldNotExposeOtp()
    {
        var phone = await CreateUniquePhoneAsync();

        using var response = await _client.PostAsJsonAsync(
            RequestEndpoint,
            new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var body = await response.Content
            .ReadAsStringAsync();

        using var document = JsonDocument.Parse(body);

        var root = document.RootElement;

        AssertJsonProperties(
            root,
            "accepted",
            "challengeId",
            "retryAfterSeconds");

        var code =
            _factory.SmsSender.GetLatestCode(phone);

        Assert.Matches(
            "^[0-9]{6}$",
            code);

        Assert.False(
            ContainsStringValue(root, code));

        Assert.False(
            root.TryGetProperty("code", out _));

        Assert.False(
            root.TryGetProperty("otp", out _));

        Assert.False(
            root.TryGetProperty("codeHmac", out _));

        Assert.False(
            root.TryGetProperty("phoneE164", out _));
    }

    // =================================================
    // 11. Login response must expose only its contract
    // =================================================

    [Fact]
    public async Task VerifyOtp_Response_ShouldNotExposeInternalFields()
    {
        var phone = await CreateUniquePhoneAsync();

        var challenge = await RequestOtpAsync(phone);

        using var response = await VerifyOtpAsync(
            challenge.ChallengeId,
            challenge.Code);

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var body = await response.Content
            .ReadAsStringAsync();

        using var document = JsonDocument.Parse(body);

        var root = document.RootElement;

        AssertJsonProperties(
            root,
            "userId",
            "isNewlyCreated",
            "sessionId",
            "accessToken",
            "accessTokenExpiresAtUtc",
            "refreshToken",
            "refreshTokenExpiresAtUtc",
            "sessionExpiresAtUtc",
            "tokenType");

        Assert.False(
            ContainsStringValue(root, phone));

        Assert.False(
            ContainsStringValue(root, challenge.Code));

        Assert.False(
            root.TryGetProperty("passwordHash", out _));

        Assert.False(
            root.TryGetProperty("securityStamp", out _));

        Assert.False(
            root.TryGetProperty("concurrencyStamp", out _));

        Assert.False(
            root.TryGetProperty("tokenHash", out _));

        Assert.False(
            root.TryGetProperty("codeHmac", out _));

        Assert.False(
            root.TryGetProperty("signingKey", out _));

        Assert.False(
            root.TryGetProperty("otpPepper", out _));
    }

    // =================================================
    // 12. Internal exception status mapping
    // =================================================

    [Fact]
    public async Task RequestOtp_WhenSmsSenderFails_ShouldReturnInternalServerError()
    {
        var phone = await CreateUniquePhoneAsync();

        using var failingFactory =
            CreateFailingSmsFactory();

        using var client =
            CreateHttpsClient(failingFactory);

        using var response = await client.PostAsJsonAsync(
            RequestEndpoint,
            new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content
            .ReadFromJsonAsync<ProblemDetails>();

        Assert.NotNull(problem);

        Assert.Equal(500, problem.Status);

        Assert.Equal(
            "Internal server error",
            problem.Title);

        Assert.Equal(
            "The authentication request could not be completed.",
            problem.Detail);

        Assert.True(
            problem.Extensions.ContainsKey("traceId"));

        var traceId =
            problem.Extensions["traceId"]?.ToString();

        Assert.False(
            string.IsNullOrWhiteSpace(traceId));
    }

    // =================================================
    // 13. Internal exception disclosure
    // =================================================

    [Fact]
    public async Task RequestOtp_WhenSmsSenderFails_ShouldNotExposeExceptionDetails()
    {
        var phone = await CreateUniquePhoneAsync();

        using var failingFactory =
            CreateFailingSmsFactory();

        using var client =
            CreateHttpsClient(failingFactory);

        using var response = await client.PostAsJsonAsync(
            RequestEndpoint,
            new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        var body = await response.Content
            .ReadAsStringAsync();

        AssertDoesNotContain(
            body,
            FailingSmsSender.InternalErrorMessage);

        AssertDoesNotContain(
            body,
            nameof(InvalidOperationException));

        AssertDoesNotContain(
            body,
            "StackTrace");

        AssertDoesNotContain(
            body,
            "RequestLoginOtpHandler");

        AssertDoesNotContain(
            body,
            "FailingSmsSender");

        AssertDoesNotContain(
            body,
            phone);

        using var document = JsonDocument.Parse(body);

        AssertJsonProperties(
            document.RootElement,
            "title",
            "status",
            "detail",
            "traceId");
    }

    // =================================================
    // 14. Internal error must not be cached
    // =================================================

    [Fact]
    public async Task RequestOtp_InternalErrorResponse_ShouldNotBeCached()
    {
        var phone = await CreateUniquePhoneAsync();

        using var failingFactory =
            CreateFailingSmsFactory();

        using var client =
            CreateHttpsClient(failingFactory);

        using var response = await client.PostAsJsonAsync(
            RequestEndpoint,
            new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        AssertNoStore(response);
    }

    // =================================================
    // Factory helpers
    // =================================================

    private WebApplicationFactory<Program>
        CreateFailingSmsFactory()
    {
        var factory = _factory.WithWebHostBuilder(
            builder =>
            {
                builder.ConfigureTestServices(
                    services =>
                    {
                        services.RemoveAll<ISmsSender>();

                        services.AddSingleton<
                            ISmsSender,
                            FailingSmsSender>();
                    });
            });

        try
        {
            var expectedConfiguration =
                new ApiTestConfiguration();

            ApiTestDatabase.EnsureSafeConnections(
                factory.Services,
                expectedConfiguration.ConnectionString);

            return factory;
        }
        catch
        {
            factory.Dispose();

            throw;
        }
    }

    private static HttpClient CreateHttpsClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress =
                    new Uri("https://localhost"),

                AllowAutoRedirect = false,

                HandleCookies = false
            });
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

        Assert.NotEqual(
            Guid.Empty,
            result.ChallengeId.Value);

        var code =
            _factory.SmsSender.GetLatestCode(phone);

        Assert.Matches(
            "^[0-9]{6}$",
            code);

        return (
            result.ChallengeId.Value,
            code);
    }

    private Task<HttpResponseMessage> VerifyOtpAsync(
        Guid challengeId,
        string code)
    {
        return _client.PostAsJsonAsync(
            VerifyEndpoint,
            new VerifyLoginOtpRequest(
                challengeId,
                code,
                1,
                "Security Integration Test"));
    }

    // =================================================
    // Assertion helpers
    // =================================================

    private static void AssertNoStore(
        HttpResponseMessage response)
    {
        var cacheControl =
            response.Headers.CacheControl;

        Assert.NotNull(cacheControl);

        Assert.True(
            cacheControl.NoStore,
            "Authentication responses must include no-store.");
    }

    private static void AssertJsonProperties(
        JsonElement root,
        params string[] expectedProperties)
    {
        Assert.Equal(
            JsonValueKind.Object,
            root.ValueKind);

        var actualProperties = root
            .EnumerateObject()
            .Select(x => x.Name)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        var expected = expectedProperties
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            expected,
            actualProperties);
    }

    private static bool ContainsStringValue(
        JsonElement element,
        string value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:

                return string.Equals(
                    element.GetString(),
                    value,
                    StringComparison.Ordinal);

            case JsonValueKind.Object:

                return element
                    .EnumerateObject()
                    .Any(x =>
                        ContainsStringValue(
                            x.Value,
                            value));

            case JsonValueKind.Array:

                return element
                    .EnumerateArray()
                    .Any(x =>
                        ContainsStringValue(
                            x,
                            value));

            default:

                return false;
        }
    }

    private static void AssertDoesNotContain(
        string body,
        string sensitiveValue)
    {
        Assert.False(
            body.Contains(
                sensitiveValue,
                StringComparison.OrdinalIgnoreCase),
            "The response exposed internal information.");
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

            var userExists = await db.Users
                .AnyAsync(x =>
                    x.PhoneNumber == phone);

            if (userExists)
                continue;

            var challengeExists =
                await db.PhoneOtpChallenges
                    .AnyAsync(x =>
                        x.PhoneE164 == phone);

            if (challengeExists)
                continue;

            _testPhones.Add(phone);

            return phone;
        }
    }

    // =================================================
    // Lifecycle
    // =================================================

    public Task InitializeAsync()
    {
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_testPhones.Count == 0)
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

            await using var transaction =
                await db.Database.BeginTransactionAsync();

            var userIds = await db.Users
                .Where(x =>
                    x.PhoneNumber != null &&
                    phones.Contains(x.PhoneNumber))
                .Select(x => x.Id)
                .ToArrayAsync();

            var sessionIds = await db.UserSessions
                .Where(x =>
                    userIds.Contains(x.UserId))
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
                    phones.Contains(x.PhoneE164) &&
                    x.Purpose == "Login")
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
}