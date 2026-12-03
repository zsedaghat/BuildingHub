using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using BuildingHub.Identity.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Authentication.VerifyLoginOtp;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using BuildingHub.Modules.Identity.Infrastructure.DependencyInjection;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BuildingHub.Identity.IntegrationTests;

[Collection(IdentityDatabaseCollection.Name)]
public sealed class VerifyLoginOtpIntegrationTests
{
    private const string ValidCode = "123456";
    private const string InvalidCode = "654321";

    private const string Issuer =
        "BuildingHub.Identity.Tests";

    private const string Audience =
        "BuildingHub.Api.Tests";

    // -------------------------------------------------
    // 1. New account login
    // -------------------------------------------------

    [Fact]
    public async Task Login_Should_Create_Account_And_Session_For_New_User()
    {
        await using var fixture = new TestFixture();

        var challengeId = await fixture.CreateChallengeAsync();

        var result = await fixture.LoginAsync(challengeId);

        var tokens = AssertSuccessfulLogin(
            result,
            fixture.Phone,
            expectedNewAccount: true);

        await using var db = CreateDbContext();

        var user = await db.Users
            .AsNoTracking()
            .SingleAsync(x =>
                x.PhoneNumber == fixture.Phone);

        Assert.Equal(user.Id, result.UserId);
        Assert.True(user.PhoneNumberConfirmed);

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.Equal(
            OtpChallengeStatus.Consumed,
            challenge.Status);

        Assert.NotNull(challenge.ConsumedAtUtc);
        Assert.Equal(1, challenge.AttemptCount);

        await AssertPersistedSessionAsync(
            db,
            user.Id,
            tokens,
            SessionClientType.Web,
            "Test Browser");

        ValidateJwt(
            tokens,
            user.Id,
            fixture.SigningKey);
    }

    // -------------------------------------------------
    // 2. Existing account login
    // -------------------------------------------------

    [Fact]
    public async Task Login_Should_Reuse_Existing_Account()
    {
        await using var fixture = new TestFixture();

        Guid existingUserId;

        await using (var scope =
            fixture.Provider.CreateAsyncScope())
        {
            var accountService = scope.ServiceProvider
                .GetRequiredService<IIdentityAccountService>();

            var account = await accountService
                .GetOrCreateFromVerifiedPhoneAsync(
                    fixture.Phone);

            existingUserId = account.UserId;

            Assert.True(account.IsNewlyCreated);
        }

        var challengeId =
            await fixture.CreateChallengeAsync();

        var result =
            await fixture.LoginAsync(challengeId);

        var tokens = AssertSuccessfulLogin(
            result,
            fixture.Phone,
            expectedNewAccount: false);

        Assert.Equal(
            existingUserId,
            result.UserId);

        await using var db = CreateDbContext();

        Assert.Equal(
            1,
            await db.Users.CountAsync(x =>
                x.PhoneNumber == fixture.Phone));

        await AssertPersistedSessionAsync(
            db,
            existingUserId,
            tokens,
            SessionClientType.Web,
            "Test Browser");

        ValidateJwt(
            tokens,
            existingUserId,
            fixture.SigningKey);
    }

    // -------------------------------------------------
    // 3. Independent web and mobile sessions
    // -------------------------------------------------

    [Fact]
    public async Task Login_Should_Create_Independent_Web_And_Mobile_Sessions()
    {
        await using var fixture = new TestFixture();

        var webChallenge =
            await fixture.CreateChallengeAsync();

        var webResult = await fixture.LoginAsync(
            webChallenge,
            clientType: SessionClientType.Web,
            deviceName: "Chrome");

        var webTokens = AssertSuccessfulLogin(
            webResult,
            fixture.Phone,
            expectedNewAccount: true);

        var mobileChallenge =
            await fixture.CreateChallengeAsync();

        var mobileResult = await fixture.LoginAsync(
            mobileChallenge,
            clientType: SessionClientType.Mobile,
            deviceName: "Android");

        var mobileTokens = AssertSuccessfulLogin(
            mobileResult,
            fixture.Phone,
            expectedNewAccount: false);

        Assert.Equal(
            webResult.UserId,
            mobileResult.UserId);

        Assert.NotEqual(
            webTokens.SessionId,
            mobileTokens.SessionId);

        Assert.NotEqual(
            webTokens.AccessToken,
            mobileTokens.AccessToken);

        Assert.NotEqual(
            webTokens.RefreshToken,
            mobileTokens.RefreshToken);

        var userId = webResult.UserId!.Value;

        await using var db = CreateDbContext();

        Assert.Equal(
            1,
            await db.Users.CountAsync(x =>
                x.PhoneNumber == fixture.Phone));

        Assert.Equal(
            2,
            await db.UserSessions.CountAsync(x =>
                x.UserId == userId));

        await AssertPersistedSessionAsync(
            db,
            userId,
            webTokens,
            SessionClientType.Web,
            "Chrome");

        await AssertPersistedSessionAsync(
            db,
            userId,
            mobileTokens,
            SessionClientType.Mobile,
            "Android");

        var webJti = ValidateJwt(
            webTokens,
            userId,
            fixture.SigningKey);

        var mobileJti = ValidateJwt(
            mobileTokens,
            userId,
            fixture.SigningKey);

        Assert.NotEqual(webJti, mobileJti);
    }

    // -------------------------------------------------
    // 4. Incorrect OTP
    // -------------------------------------------------

    [Fact]
    public async Task Login_With_Invalid_Code_Should_Not_Create_Account_Or_Session()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync();

        var result = await fixture.LoginAsync(
            challengeId,
            code: InvalidCode);

        AssertFailedLogin(
            result,
            "InvalidCode");

        await AssertNoAccountOrSessionAsync(
            fixture.Phone);

        await using var db = CreateDbContext();

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.Equal(
            OtpChallengeStatus.Active,
            challenge.Status);

        Assert.Equal(1, challenge.AttemptCount);

        Assert.Null(challenge.ConsumedAtUtc);
    }

    // -------------------------------------------------
    // 5. Expired OTP
    // -------------------------------------------------

    [Fact]
    public async Task Login_With_Expired_Otp_Should_Fail()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync(
                createdAtUtc:
                    DateTime.UtcNow.AddMinutes(-10));

        var result =
            await fixture.LoginAsync(challengeId);

        AssertFailedLogin(
            result,
            "InvalidOrExpiredOtp");

        await AssertNoAccountOrSessionAsync(
            fixture.Phone);

        await using var db = CreateDbContext();

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.True(
            challenge.ExpiresAtUtc <= DateTime.UtcNow);

        Assert.Equal(0, challenge.AttemptCount);

        Assert.Null(challenge.ConsumedAtUtc);
    }

    // -------------------------------------------------
    // 6. OTP replay
    // -------------------------------------------------

    [Fact]
    public async Task Login_Should_Not_Allow_Consumed_Otp_To_Be_Reused()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync();

        var firstResult =
            await fixture.LoginAsync(challengeId);

        var tokens = AssertSuccessfulLogin(
            firstResult,
            fixture.Phone,
            expectedNewAccount: true);

        var secondResult =
            await fixture.LoginAsync(challengeId);

        AssertFailedLogin(
            secondResult,
            "InvalidOrExpiredOtp");

        var userId = firstResult.UserId!.Value;

        await using var db = CreateDbContext();

        Assert.Equal(
            1,
            await db.Users.CountAsync(x =>
                x.PhoneNumber == fixture.Phone));

        Assert.Equal(
            1,
            await db.UserSessions.CountAsync(x =>
                x.UserId == userId));

        Assert.Equal(
            1,
            await db.RefreshTokens.CountAsync(x =>
                x.SessionId == tokens.SessionId));

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.Equal(
            OtpChallengeStatus.Consumed,
            challenge.Status);

        Assert.Equal(1, challenge.AttemptCount);

        Assert.NotNull(challenge.ConsumedAtUtc);
    }

    // -------------------------------------------------
    // 7. Invalid client type
    // -------------------------------------------------

    [Fact]
    public async Task Login_With_Invalid_ClientType_Should_Not_Consume_Otp()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync();

        var result = await fixture.LoginAsync(
            challengeId,
            clientType: (SessionClientType)999);

        AssertFailedLogin(
            result,
            "InvalidClientType");

        await AssertNoAccountOrSessionAsync(
            fixture.Phone);

        await AssertChallengeNotConsumedAsync(
            challengeId);

        // The same OTP must still be usable.
        var retryResult =
            await fixture.LoginAsync(challengeId);

        AssertSuccessfulLogin(
            retryResult,
            fixture.Phone,
            expectedNewAccount: true);
    }

    // -------------------------------------------------
    // 8. Invalid device name
    // -------------------------------------------------

    [Fact]
    public async Task Login_With_Invalid_DeviceName_Should_Not_Consume_Otp()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync();

        var result = await fixture.LoginAsync(
            challengeId,
            deviceName: new string('A', 101));

        AssertFailedLogin(
            result,
            "InvalidDeviceName");

        await AssertNoAccountOrSessionAsync(
            fixture.Phone);

        await AssertChallengeNotConsumedAsync(
            challengeId);

        // Correcting the device name must allow login.
        var retryResult = await fixture.LoginAsync(
            challengeId,
            deviceName: "Valid Device");

        AssertSuccessfulLogin(
            retryResult,
            fixture.Phone,
            expectedNewAccount: true);
    }

    // -------------------------------------------------
    // 9. Incorrect OTP purpose
    // -------------------------------------------------

    [Fact]
    public async Task Login_Should_Reject_Otp_With_Different_Purpose()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync(
                purpose: "ChangePhone");

        var result =
            await fixture.LoginAsync(challengeId);

        AssertFailedLogin(
            result,
            "InvalidOrExpiredOtp");

        await AssertNoAccountOrSessionAsync(
            fixture.Phone);

        await AssertChallengeNotConsumedAsync(
            challengeId);

        await using var db = CreateDbContext();

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.Equal(
            "ChangePhone",
            challenge.Purpose);
    }

    // -------------------------------------------------
    // 10. Concurrent OTP login
    // -------------------------------------------------

    [Fact]
    public async Task Concurrent_Login_Should_Allow_Only_One_Success()
    {
        await using var fixture = new TestFixture();

        var challengeId =
            await fixture.CreateChallengeAsync();

        using var cts =
            new CancellationTokenSource(
                TimeSpan.FromSeconds(30));

        var startGate =
            new TaskCompletionSource<bool>(
                TaskCreationOptions
                    .RunContinuationsAsynchronously);

        var firstReady =
            new TaskCompletionSource<bool>(
                TaskCreationOptions
                    .RunContinuationsAsynchronously);

        var secondReady =
            new TaskCompletionSource<bool>(
                TaskCreationOptions
                    .RunContinuationsAsynchronously);

        async Task<VerifyLoginOtpResult> ExecuteAsync(
            TaskCompletionSource<bool> ready)
        {
            await using var scope =
                fixture.Provider.CreateAsyncScope();

            var handler = scope.ServiceProvider
                .GetRequiredService<VerifyLoginOtpHandler>();

            var command = new VerifyLoginOtpCommand(
                challengeId,
                ValidCode,
                SessionClientType.Web,
                "Concurrent Browser");

            ready.TrySetResult(true);

            await startGate.Task.WaitAsync(cts.Token);

            return await handler.Handle(
                command,
                cts.Token);
        }

        var firstTask = ExecuteAsync(firstReady);
        var secondTask = ExecuteAsync(secondReady);

        VerifyLoginOtpResult[] results;

        try
        {
            await Task.WhenAll(
                    firstReady.Task,
                    secondReady.Task)
                .WaitAsync(cts.Token);

            startGate.TrySetResult(true);

            results = await Task.WhenAll(
                firstTask,
                secondTask);
        }
        finally
        {
            startGate.TrySetResult(true);

            cts.Cancel();

            // Ensure both operations finish before
            // fixture cleanup starts.
            try
            {
                await Task.WhenAll(
                    firstTask,
                    secondTask);
            }
            catch
            {
                // The original exception is propagated
                // by the main try block.
            }
        }

        var successful = Assert.Single(
            results,
            x => x.Succeeded);

        var rejected = Assert.Single(
            results,
            x => !x.Succeeded);

        var tokens = AssertSuccessfulLogin(
            successful,
            fixture.Phone,
            expectedNewAccount: true);

        AssertFailedLogin(
            rejected,
            "InvalidOrExpiredOtp");

        var userId = successful.UserId!.Value;

        await using var db = CreateDbContext();

        Assert.Equal(
            1,
            await db.Users.CountAsync(x =>
                x.PhoneNumber == fixture.Phone));

        Assert.Equal(
            1,
            await db.UserSessions.CountAsync(x =>
                x.UserId == userId));

        Assert.Equal(
            1,
            await db.RefreshTokens.CountAsync(x =>
                x.SessionId == tokens.SessionId));

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.Equal(
            OtpChallengeStatus.Consumed,
            challenge.Status);

        Assert.Equal(1, challenge.AttemptCount);

        Assert.NotNull(challenge.ConsumedAtUtc);

        await AssertPersistedSessionAsync(
            db,
            userId,
            tokens,
            SessionClientType.Web,
            "Concurrent Browser");

        ValidateJwt(
            tokens,
            userId,
            fixture.SigningKey);
    }

    // -------------------------------------------------
    // Database helpers
    // -------------------------------------------------

    private static IdentityDbContext CreateDbContext()
    {
        return new IdentityDbContext(
            IdentityTestDatabase.CreateOptions());
    }

    private static async Task
        AssertChallengeNotConsumedAsync(
            Guid challengeId)
    {
        await using var db = CreateDbContext();

        var challenge = await db.PhoneOtpChallenges
            .AsNoTracking()
            .SingleAsync(x => x.Id == challengeId);

        Assert.Equal(
            OtpChallengeStatus.Active,
            challenge.Status);

        Assert.Equal(0, challenge.AttemptCount);

        Assert.Null(challenge.ConsumedAtUtc);
    }

    private static async Task
        AssertNoAccountOrSessionAsync(string phone)
    {
        await using var db = CreateDbContext();

        var userIds = await db.Users
            .AsNoTracking()
            .Where(x => x.PhoneNumber == phone)
            .Select(x => x.Id)
            .ToListAsync();

        Assert.Empty(userIds);

        Assert.False(
            await db.UserSessions.AnyAsync(x =>
                userIds.Contains(x.UserId)));
    }

    private static async Task AssertPersistedSessionAsync(
        IdentityDbContext db,
        Guid userId,
        SessionCreationResult tokens,
        SessionClientType clientType,
        string? deviceName)
    {
        var session = await db.UserSessions
            .AsNoTracking()
            .SingleAsync(x =>
                x.Id == tokens.SessionId);

        Assert.Equal(userId, session.UserId);

        Assert.Equal(
            clientType,
            session.ClientType);

        Assert.Equal(
            deviceName,
            session.DeviceName);

        Assert.Null(session.RevokedAtUtc);
        Assert.Null(session.RevocationReason);

        Assert.Equal(
            session.CreatedAtUtc,
            session.LastSeenAtUtc);

        Assert.Equal(
            session.CreatedAtUtc.AddDays(90),
            session.AbsoluteExpiresAtUtc);

        // PostgreSQL timestamps have microsecond
        // precision, unlike .NET DateTime.
        AssertTimestampClose(
            tokens.SessionExpiresAtUtc,
            session.AbsoluteExpiresAtUtc);

        var refreshToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(x =>
                x.SessionId == session.Id);

        var expectedHash = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(
                        tokens.RefreshToken)))
            .ToLowerInvariant();

        Assert.Equal(
            expectedHash,
            refreshToken.TokenHash);

        Assert.NotEqual(
            tokens.RefreshToken,
            refreshToken.TokenHash);

        Assert.Equal(
            64,
            refreshToken.TokenHash.Length);

        Assert.Equal(
            43,
            tokens.RefreshToken.Length);

        Assert.Matches(
            @"^[A-Za-z0-9_-]{43}$",
            tokens.RefreshToken);

        Assert.Null(refreshToken.ConsumedAtUtc);
        Assert.Null(refreshToken.RevokedAtUtc);
        Assert.Null(refreshToken.ReplacedByTokenId);

        Assert.Equal(
            session.CreatedAtUtc,
            refreshToken.CreatedAtUtc);

        Assert.Equal(
            refreshToken.CreatedAtUtc.AddDays(30),
            refreshToken.ExpiresAtUtc);

        AssertTimestampClose(
            tokens.RefreshTokenExpiresAtUtc,
            refreshToken.ExpiresAtUtc);

        Assert.True(
            tokens.AccessTokenExpiresAtUtc <=
            tokens.SessionExpiresAtUtc);

        Assert.True(
            refreshToken.ExpiresAtUtc <=
            session.AbsoluteExpiresAtUtc);
    }

    private static void AssertTimestampClose(
        DateTime expected,
        DateTime actual)
    {
        var difference =
            Math.Abs(expected.Ticks - actual.Ticks);

        Assert.InRange(
            difference,
            0L,
            9L);
    }

    // -------------------------------------------------
    // Result assertions
    // -------------------------------------------------

    private static SessionCreationResult
        AssertSuccessfulLogin(
            VerifyLoginOtpResult result,
            string expectedPhone,
            bool expectedNewAccount)
    {
        Assert.True(result.Succeeded);

        Assert.Null(result.ErrorCode);

        Assert.Equal(
            expectedPhone,
            result.VerifiedPhoneE164);

        Assert.NotNull(result.UserId);

        Assert.NotEqual(
            Guid.Empty,
            result.UserId!.Value);

        Assert.Equal(
            expectedNewAccount,
            result.IsNewlyCreated);

        var tokens =
            Assert.IsType<SessionCreationResult>(
                result.Tokens);

        Assert.NotEqual(
            Guid.Empty,
            tokens.SessionId);

        Assert.False(
            string.IsNullOrWhiteSpace(
                tokens.AccessToken));

        Assert.False(
            string.IsNullOrWhiteSpace(
                tokens.RefreshToken));

        return tokens;
    }

    private static void AssertFailedLogin(
        VerifyLoginOtpResult result,
        string expectedErrorCode)
    {
        Assert.False(result.Succeeded);

        Assert.Equal(
            expectedErrorCode,
            result.ErrorCode);

        Assert.Null(result.UserId);

        Assert.Null(result.VerifiedPhoneE164);

        Assert.False(result.IsNewlyCreated);

        Assert.Null(result.Tokens);
    }

    // -------------------------------------------------
    // JWT validation
    // -------------------------------------------------

    private static Guid ValidateJwt(
        SessionCreationResult tokens,
        Guid userId,
        string signingKey)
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

            IssuerSigningKey =
                new SymmetricSecurityKey(
                    Convert.FromBase64String(
                        signingKey)),

            RequireSignedTokens = true,

            RequireExpirationTime = true,

            ValidateLifetime = true,

            ClockSkew = TimeSpan.Zero,

            ValidAlgorithms = new[]
            {
                SecurityAlgorithms.HmacSha256
            }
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

        Assert.True(
            Guid.TryParse(
                principal.FindFirst("jti")?.Value,
                out var jti));

        Assert.NotEqual(Guid.Empty, jti);

        Assert.Equal(
            SecurityAlgorithms.HmacSha256,
            jwt.Header.Alg);

        Assert.Equal(
            tokens.AccessTokenExpiresAtUtc,
            jwt.ValidTo);

        Assert.Equal(
            jwt.ValidFrom.AddMinutes(15),
            jwt.ValidTo);

        return jti;
    }

    // -------------------------------------------------
    // Test fixture
    // -------------------------------------------------

    private sealed class TestFixture : IAsyncDisposable
    {
        public string Phone { get; }

        public string SigningKey { get; }

        public ServiceProvider Provider { get; }

        public TestFixture()
        {
            Phone = CreateUniquePhone();

            SigningKey = Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(32));

            var otpPepper = Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(32));

            var configuration =
                new ConfigurationBuilder()
                    .AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["Security:OtpPepper"] =
                                otpPepper,

                            ["Jwt:Issuer"] =
                                Issuer,

                            ["Jwt:Audience"] =
                                Audience,

                            ["Jwt:SigningKey"] =
                                SigningKey,

                            ["Jwt:AccessTokenExpirationMinutes"] =
                                "15",

                            ["Session:RefreshTokenExpirationDays"] =
                                "30",

                            ["Session:AbsoluteSessionExpirationDays"] =
                                "90"
                        })
                    .Build();

            // Reuse the existing test database guard.
            using var db = CreateDbContext();

            var connectionString =
                db.Database.GetConnectionString()
                ?? throw new InvalidOperationException(
                    "Test connection string is missing.");

            var services = new ServiceCollection();

            services.AddLogging();

            services.AddAuthentication();

            services.AddLogging();

            services.AddSingleton<IConfiguration>(
                configuration);

            services.AddSingleton<TimeProvider>(
                TimeProvider.System);

            services.AddIdentityInfrastructure(
                connectionString);

            services.AddJwtInfrastructure(
                configuration);

            services.AddSessionInfrastructure(
                configuration);

            services.AddScoped<VerifyLoginOtpHandler>();

            Provider = services.BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateScopes = true,
                    ValidateOnBuild = true
                });
        }

        public async Task<Guid> CreateChallengeAsync(
            string purpose = "Login",
            DateTime? createdAtUtc = null)
        {
            var challengeId = Guid.NewGuid();

            await using var scope =
                Provider.CreateAsyncScope();

            var otpCodeService = scope.ServiceProvider
                .GetRequiredService<IOtpCodeService>();

            var codeHmac = otpCodeService.ComputeHmac(
                challengeId,
                Phone,
                ValidCode);

            var challenge = PhoneOtpChallenge.Create(
                challengeId,
                Phone,
                purpose,
                codeHmac,
                createdAtUtc ?? DateTime.UtcNow,
                expirationMinutes: 5,
                maxAttempts: 5,
                resendCooldownSeconds: 60);

            await using var db = CreateDbContext();

            db.PhoneOtpChallenges.Add(challenge);

            await db.SaveChangesAsync();

            return challengeId;
        }

        public async Task<VerifyLoginOtpResult> LoginAsync(
            Guid challengeId,
            string code = ValidCode,
            SessionClientType clientType =
                SessionClientType.Web,
            string? deviceName = "Test Browser",
            CancellationToken cancellationToken = default)
        {
            await using var scope =
                Provider.CreateAsyncScope();

            var handler = scope.ServiceProvider
                .GetRequiredService<VerifyLoginOtpHandler>();

            var command = new VerifyLoginOtpCommand(
                challengeId,
                code,
                clientType,
                deviceName);

            return await handler.Handle(
                command,
                cancellationToken);
        }

        private static string CreateUniquePhone()
        {
            var number =
                RandomNumberGenerator.GetInt32(
                    100_000_000,
                    999_999_999);

            return $"+989{number}";
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await CleanupAsync();
            }
            finally
            {
                await Provider.DisposeAsync();
            }
        }

        private async Task CleanupAsync()
        {
            await using var db = CreateDbContext();

            var userIds = await db.Users
                .Where(x => x.PhoneNumber == Phone)
                .Select(x => x.Id)
                .ToListAsync();

            var sessionIds = await db.UserSessions
                .Where(x => userIds.Contains(x.UserId))
                .Select(x => x.Id)
                .ToListAsync();

            await db.RefreshTokens
                .Where(x =>
                    sessionIds.Contains(x.SessionId))
                .ExecuteDeleteAsync();

            await db.UserSessions
                .Where(x =>
                    userIds.Contains(x.UserId))
                .ExecuteDeleteAsync();

            await db.PhoneOtpChallenges
                .Where(x => x.PhoneE164 == Phone)
                .ExecuteDeleteAsync();

            await db.Users
                .Where(x => userIds.Contains(x.Id))
                .ExecuteDeleteAsync();
        }
    }
}