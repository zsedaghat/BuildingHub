using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BuildingHub.Api.Contracts.Authentication;
using BuildingHub.Api.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingHub.Api.IntegrationTests.Authentication;

public sealed class RequestLoginOtpApiTests
    : IClassFixture<BuildingHubApiFactory>,
      IAsyncLifetime
{
    private const string Endpoint =
        "/api/auth/otp/request";

    private readonly BuildingHubApiFactory _factory;

    private readonly HttpClient _client;

    private readonly HashSet<string> _testPhones = new();

    public RequestLoginOtpApiTests(
        BuildingHubApiFactory factory)
    {
        _factory = factory;

        _client = factory.CreateHttpsClient();
    }

    [Fact]
    public async Task RequestOtp_WithValidPhone_ShouldReturnOk()
    {
        var phone = CreateUniquePhone();

        using var response = await _client.PostAsJsonAsync(
            Endpoint,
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

        Assert.Null(result.RetryAfterSeconds);
    }

    [Fact]
    public async Task RequestOtp_ShouldPersistChallenge()
    {
        var phone = CreateUniquePhone();

        var result = await RequestOtpAsync(phone);

        using var scope =
            _factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var challenge = await dbContext.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x =>
                x.Id == result.ChallengeId!.Value);

        Assert.Equal(
            phone,
            challenge.PhoneE164);

        Assert.Equal(
            "Login",
            challenge.Purpose);

        Assert.Equal(
            OtpChallengeStatus.Active,
            challenge.Status);

        Assert.Equal(
            0,
            challenge.AttemptCount);

        Assert.Equal(
            5,
            challenge.MaxAttempts);

        Assert.Null(challenge.ConsumedAtUtc);

        Assert.Equal(
            32,
            challenge.CodeHmac.Length);

        Assert.Equal(
            TimeSpan.FromMinutes(5),
            challenge.ExpiresAtUtc -
            challenge.CreatedAtUtc);

        Assert.Equal(
            TimeSpan.FromSeconds(60),
            challenge.ResendAvailableAtUtc -
            challenge.CreatedAtUtc);
    }

    [Fact]
    public async Task RequestOtp_ShouldSendExactlyOneSms()
    {
        var phone = CreateUniquePhone();

        await RequestOtpAsync(phone);

        Assert.Equal(
            1,
            _factory.SmsSender.GetMessageCount(phone));

        var code =
            _factory.SmsSender.GetLatestCode(phone);

        Assert.Matches(
            "^[0-9]{6}$",
            code);
    }

    [Fact]
    public async Task RequestOtp_ShouldPersistCorrectHmac()
    {
        var phone = CreateUniquePhone();

        var result = await RequestOtpAsync(phone);

        var challengeId =
            result.ChallengeId!.Value;

        var code =
            _factory.SmsSender.GetLatestCode(phone);

        using var scope =
            _factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var otpCodeService = scope.ServiceProvider
            .GetRequiredService<IOtpCodeService>();

        var challenge = await dbContext.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        var expectedHmac =
            otpCodeService.ComputeHmac(
                challengeId,
                phone,
                code);

        Assert.Equal(
            32,
            challenge.CodeHmac.Length);

        Assert.True(
            CryptographicOperations.FixedTimeEquals(
                expectedHmac,
                challenge.CodeHmac),
            "The persisted OTP HMAC is invalid.");
    }

    [Theory]
    [InlineData("09123456789")]
    [InlineData("+98912ABC789")]
    [InlineData("+989")]
    [InlineData("+1234567890123456")]
    [InlineData("")]
    [InlineData(null)]
    public async Task RequestOtp_WithInvalidPhone_ShouldReturnBadRequest(
        string? phone)
    {
        using var response = await _client.PostAsJsonAsync(
            Endpoint,
            new
            {
                PhoneE164 = phone
            });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);

        if (phone is not null)
        {
            Assert.Equal(
                0,
                _factory.SmsSender.GetMessageCount(phone));
        }
    }

    [Fact]
    public async Task RequestOtp_DuringCooldown_ShouldNotSendAnotherSms()
    {
        var phone = CreateUniquePhone();

        var firstResult =
            await RequestOtpAsync(phone);

        using var secondResponse =
            await _client.PostAsJsonAsync(
                Endpoint,
                new RequestLoginOtpRequest(phone));

        Assert.Equal(
            HttpStatusCode.OK,
            secondResponse.StatusCode);

        var secondResult = await secondResponse.Content
            .ReadFromJsonAsync<RequestLoginOtpResponse>();

        Assert.NotNull(secondResult);

        Assert.True(secondResult.Accepted);

        Assert.Null(secondResult.ChallengeId);

        Assert.NotNull(
            secondResult.RetryAfterSeconds);

        Assert.InRange(
            secondResult.RetryAfterSeconds.Value,
            1,
            60);

        Assert.Equal(
            1,
            _factory.SmsSender.GetMessageCount(phone));

        using var scope =
            _factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var challenges = await dbContext.PhoneOtpChallenges
            .AsNoTracking()
            .Where(x =>
                x.PhoneE164 == phone &&
                x.Purpose == "Login")
            .ToListAsync();

        var challenge = Assert.Single(challenges);

        Assert.Equal(
            firstResult.ChallengeId!.Value,
            challenge.Id);

        Assert.Equal(
            OtpChallengeStatus.Active,
            challenge.Status);
    }

    [Fact]
    public async Task RequestOtp_ForDifferentPhones_ShouldCreateIndependentChallenges()
    {
        var firstPhone = CreateUniquePhone();

        var secondPhone = CreateUniquePhone();

        var firstResult =
            await RequestOtpAsync(firstPhone);

        var secondResult =
            await RequestOtpAsync(secondPhone);

        Assert.NotEqual(
            firstResult.ChallengeId,
            secondResult.ChallengeId);

        Assert.Equal(
            1,
            _factory.SmsSender.GetMessageCount(firstPhone));

        Assert.Equal(
            1,
            _factory.SmsSender.GetMessageCount(secondPhone));

        using var scope =
            _factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        var firstChallenge =
            await dbContext.PhoneOtpChallenges
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == firstResult.ChallengeId!.Value);

        var secondChallenge =
            await dbContext.PhoneOtpChallenges
                .AsNoTracking()
                .SingleAsync(x =>
                    x.Id == secondResult.ChallengeId!.Value);

        Assert.Equal(
            firstPhone,
            firstChallenge.PhoneE164);

        Assert.Equal(
            secondPhone,
            secondChallenge.PhoneE164);
    }

    private async Task<RequestLoginOtpResponse> RequestOtpAsync(
        string phone)
    {
        using var response =
            await _client.PostAsJsonAsync(
                Endpoint,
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

        return result;
    }

    private string CreateUniquePhone()
    {
        string phone;

        do
        {
            var number =
                RandomNumberGenerator.GetInt32(
                    100_000_000,
                    1_000_000_000);

            phone = $"+989{number}";
        }
        while (!_testPhones.Add(phone));

        return phone;
    }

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

            var dbContext = scope.ServiceProvider
                .GetRequiredService<IdentityDbContext>();

            var phones = _testPhones.ToArray();

            await dbContext.PhoneOtpChallenges
                .Where(x =>
                    phones.Contains(x.PhoneE164) &&
                    x.Purpose == "Login")
                .ExecuteDeleteAsync();
        }
        finally
        {
            _factory.SmsSender.Clear();

            _client.Dispose();
        }
    }
}