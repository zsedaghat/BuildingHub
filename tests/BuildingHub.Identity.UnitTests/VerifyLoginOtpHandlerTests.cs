using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Authentication.VerifyLoginOtp;
using BuildingHub.Modules.Identity.Domain.Enums;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class VerifyLoginOtpHandlerTests
{
    private const string VerifiedPhone = "+989121234567";
    private const string ValidCode = "123456";

    private static readonly Guid ChallengeId =
        Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly Guid UserId =
        Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly Guid SessionId =
        Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly DateTime NowUtc =
        new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    // -------------------------------------------------
    // 1. Successful login
    // -------------------------------------------------

    [Theory]
    [InlineData(true, SessionClientType.Web)]
    [InlineData(false, SessionClientType.Web)]
    [InlineData(true, SessionClientType.Mobile)]
    [InlineData(false, SessionClientType.Mobile)]
    public async Task ValidCode_Should_Create_Session_And_Return_Tokens(
        bool isNewlyCreated,
        SessionClientType clientType)
    {
        var fixture = new TestFixture();

        fixture.Account.Result =
            new IdentityAccountResolutionResult(
                UserId,
                isNewlyCreated);

        using var cts = new CancellationTokenSource();

        var command = new VerifyLoginOtpCommand(
            ChallengeId,
            ValidCode,
            clientType,
            "Test Device");

        var result = await fixture.Handler.Handle(
            command,
            cts.Token);

        Assert.True(result.Succeeded);
        Assert.Null(result.ErrorCode);

        Assert.Equal(
            VerifiedPhone,
            result.VerifiedPhoneE164);

        Assert.Equal(UserId, result.UserId);

        Assert.Equal(
            isNewlyCreated,
            result.IsNewlyCreated);

        var tokens = Assert.IsType<SessionCreationResult>(
            result.Tokens);

        Assert.Same(
            fixture.Session.Result,
            tokens);

        Assert.Equal(
            SessionId,
            tokens.SessionId);

        Assert.Equal(
            "test-access-token",
            tokens.AccessToken);

        Assert.Equal(
            "test-refresh-token",
            tokens.RefreshToken);

        Assert.Equal(
            NowUtc.AddMinutes(15),
            tokens.AccessTokenExpiresAtUtc);

        Assert.Equal(
            NowUtc.AddDays(30),
            tokens.RefreshTokenExpiresAtUtc);

        Assert.Equal(
            NowUtc.AddDays(90),
            tokens.SessionExpiresAtUtc);

        // Verify OTP repository arguments.

        Assert.Equal(1, fixture.Otp.Calls);

        Assert.Equal(
            ChallengeId,
            fixture.Otp.LastChallengeId);

        Assert.Equal(
            ValidCode,
            fixture.Otp.LastCode);

        Assert.Equal(
            cts.Token,
            fixture.Otp.LastCancellationToken);

        // Verify account service arguments.

        Assert.Equal(1, fixture.Account.Calls);

        Assert.Equal(
            VerifiedPhone,
            fixture.Account.LastPhone);

        Assert.Equal(
            cts.Token,
            fixture.Account.LastCancellationToken);

        // Verify session service arguments.

        Assert.Equal(1, fixture.Session.Calls);

        Assert.Equal(
            UserId,
            fixture.Session.LastUserId);

        Assert.Equal(
            clientType,
            fixture.Session.LastClientType);

        Assert.Equal(
            "Test Device",
            fixture.Session.LastDeviceName);

        Assert.Equal(
            cts.Token,
            fixture.Session.LastCancellationToken);

        // Verify operation order.

        Assert.Equal(
            new[]
            {
                "OTP",
                "Account",
                "Session"
            },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 2. Invalid challenge ID
    // -------------------------------------------------

    [Fact]
    public async Task EmptyChallengeId_Should_Fail_Without_Consuming_Otp()
    {
        var fixture = new TestFixture();

        var command = new VerifyLoginOtpCommand(
            Guid.Empty,
            ValidCode,
            SessionClientType.Web);

        var result = await fixture.Handler.Handle(
            command,
            CancellationToken.None);

        AssertFailure(
            result,
            "InvalidChallengeId");

        AssertNoDependenciesCalled(fixture);
    }

    // -------------------------------------------------
    // 3. Invalid code input
    // -------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyCode_Should_Fail_Without_Consuming_Otp(
        string? code)
    {
        var fixture = new TestFixture();

        var command = new VerifyLoginOtpCommand(
            ChallengeId,
            code!,
            SessionClientType.Web);

        var result = await fixture.Handler.Handle(
            command,
            CancellationToken.None);

        AssertFailure(
            result,
            "InvalidCode");

        AssertNoDependenciesCalled(fixture);
    }

    // -------------------------------------------------
    // 4. Invalid client type
    // -------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(999)]
    public async Task InvalidClientType_Should_Fail_Without_Consuming_Otp(
        int clientType)
    {
        var fixture = new TestFixture();

        var command = new VerifyLoginOtpCommand(
            ChallengeId,
            ValidCode,
            (SessionClientType)clientType);

        var result = await fixture.Handler.Handle(
            command,
            CancellationToken.None);

        AssertFailure(
            result,
            "InvalidClientType");

        AssertNoDependenciesCalled(fixture);
    }

    // -------------------------------------------------
    // 5. Invalid device name
    // -------------------------------------------------

    [Fact]
    public async Task LongDeviceName_Should_Fail_Without_Consuming_Otp()
    {
        var fixture = new TestFixture();

        var command = new VerifyLoginOtpCommand(
            ChallengeId,
            ValidCode,
            SessionClientType.Web,
            new string('A', 101));

        var result = await fixture.Handler.Handle(
            command,
            CancellationToken.None);

        AssertFailure(
            result,
            "InvalidDeviceName");

        AssertNoDependenciesCalled(fixture);
    }

    // -------------------------------------------------
    // 6. Valid optional device name
    // -------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Chrome on Windows")]
    public async Task OptionalDeviceName_Should_Be_Forwarded_To_SessionService(
        string? deviceName)
    {
        var fixture = new TestFixture();

        var command = new VerifyLoginOtpCommand(
            ChallengeId,
            ValidCode,
            SessionClientType.Web,
            deviceName);

        var result = await fixture.Handler.Handle(
            command,
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Tokens);

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(1, fixture.Account.Calls);
        Assert.Equal(1, fixture.Session.Calls);

        Assert.Equal(
            deviceName,
            fixture.Session.LastDeviceName);
    }

    // -------------------------------------------------
    // 7. OTP verification failures
    // -------------------------------------------------

    [Theory]
    [InlineData(
        OtpVerificationResult.InvalidCode,
        "InvalidCode")]
    [InlineData(
        OtpVerificationResult.Unavailable,
        "InvalidOrExpiredOtp")]
    public async Task FailedOtpVerification_Should_Not_Create_Account_Or_Session(
        OtpVerificationResult verificationResult,
        string expectedErrorCode)
    {
        var fixture = new TestFixture();

        fixture.Otp.Outcome =
            new OtpVerificationOutcome(
                verificationResult);

        var result = await fixture.Handler.Handle(
            CreateValidCommand(),
            CancellationToken.None);

        AssertFailure(
            result,
            expectedErrorCode);

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(0, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Equal(
            new[] { "OTP" },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 8. Missing verified phone
    // -------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingVerifiedPhone_Should_Not_Create_Account_Or_Session(
        string? phone)
    {
        var fixture = new TestFixture();

        fixture.Otp.Outcome =
            new OtpVerificationOutcome(
                OtpVerificationResult.Success,
                phone);

        var result = await fixture.Handler.Handle(
            CreateValidCommand(),
            CancellationToken.None);

        AssertFailure(
            result,
            "VerificationContextUnavailable");

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(0, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Equal(
            new[] { "OTP" },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 9. OTP repository exception
    // -------------------------------------------------

    [Fact]
    public async Task OtpRepositoryFailure_Should_Not_Create_Account_Or_Session()
    {
        var fixture = new TestFixture();

        var expectedException =
            new InvalidOperationException(
                "OTP repository failed.");

        fixture.Otp.Error = expectedException;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.Handler.Handle(
                    CreateValidCommand(),
                    CancellationToken.None));

        Assert.Same(
            expectedException,
            exception);

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(0, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Equal(
            new[] { "OTP" },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 10. Account service exception
    // -------------------------------------------------

    [Fact]
    public async Task AccountServiceFailure_Should_Not_Create_Session()
    {
        var fixture = new TestFixture();

        var expectedException =
            new InvalidOperationException(
                "Account resolution failed.");

        fixture.Account.Error = expectedException;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.Handler.Handle(
                    CreateValidCommand(),
                    CancellationToken.None));

        Assert.Same(
            expectedException,
            exception);

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(1, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Equal(
            new[]
            {
                "OTP",
                "Account"
            },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 11. Session creation exception
    // -------------------------------------------------

    [Fact]
    public async Task SessionCreationFailure_Should_Not_Return_Successful_Login()
    {
        var fixture = new TestFixture();

        var expectedException =
            new InvalidOperationException(
                "Session creation failed.");

        fixture.Session.Error = expectedException;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.Handler.Handle(
                    CreateValidCommand(),
                    CancellationToken.None));

        Assert.Same(
            expectedException,
            exception);

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(1, fixture.Account.Calls);
        Assert.Equal(1, fixture.Session.Calls);

        Assert.Equal(
            new[]
            {
                "OTP",
                "Account",
                "Session"
            },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 12. Cancellation before handling
    // -------------------------------------------------

    [Fact]
    public async Task CancelledRequest_Should_Not_Call_Any_Dependency()
    {
        var fixture = new TestFixture();

        using var cts = new CancellationTokenSource();

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Handler.Handle(
                CreateValidCommand(),
                cts.Token));

        AssertNoDependenciesCalled(fixture);
    }

    // -------------------------------------------------
    // 13. Cancellation during OTP verification
    // -------------------------------------------------

    [Fact]
    public async Task CancellationDuringOtpVerification_Should_Not_Create_Account()
    {
        var fixture = new TestFixture();

        using var cts = new CancellationTokenSource();

        fixture.Otp.BeforeCompletion =
            () => cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Handler.Handle(
                CreateValidCommand(),
                cts.Token));

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(0, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Equal(
            new[] { "OTP" },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 14. Cancellation during account resolution
    // -------------------------------------------------

    [Fact]
    public async Task CancellationDuringAccountResolution_Should_Not_Create_Session()
    {
        var fixture = new TestFixture();

        using var cts = new CancellationTokenSource();

        fixture.Account.BeforeCompletion =
            () => cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Handler.Handle(
                CreateValidCommand(),
                cts.Token));

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(1, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Equal(
            new[]
            {
                "OTP",
                "Account"
            },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 15. Cancellation during session creation
    // -------------------------------------------------

    [Fact]
    public async Task CancellationDuringSessionCreation_Should_Not_Return_Tokens()
    {
        var fixture = new TestFixture();

        using var cts = new CancellationTokenSource();

        fixture.Session.BeforeCompletion =
            () => cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Handler.Handle(
                CreateValidCommand(),
                cts.Token));

        Assert.Equal(1, fixture.Otp.Calls);
        Assert.Equal(1, fixture.Account.Calls);
        Assert.Equal(1, fixture.Session.Calls);

        Assert.Equal(
            new[]
            {
                "OTP",
                "Account",
                "Session"
            },
            fixture.CallOrder.ToArray());
    }

    // -------------------------------------------------
    // 16. Sensitive information in ToString
    // -------------------------------------------------

    [Fact]
    public async Task LoginResultToString_Should_Not_Expose_Sensitive_Data()
    {
        var fixture = new TestFixture();

        var result = await fixture.Handler.Handle(
            CreateValidCommand(),
            CancellationToken.None);

        Assert.True(result.Succeeded);

        var tokens = Assert.IsType<SessionCreationResult>(
            result.Tokens);

        var text = result.ToString();

        Assert.DoesNotContain(
            VerifiedPhone,
            text);

        Assert.DoesNotContain(
            UserId.ToString(),
            text);

        Assert.DoesNotContain(
            SessionId.ToString(),
            text);

        Assert.DoesNotContain(
            tokens.AccessToken,
            text);

        Assert.DoesNotContain(
            tokens.RefreshToken,
            text);

        Assert.Contains(
            "Succeeded = True",
            text);
    }

    // -------------------------------------------------
    // Command helper
    // -------------------------------------------------

    private static VerifyLoginOtpCommand CreateValidCommand()
    {
        return new VerifyLoginOtpCommand(
            ChallengeId,
            ValidCode,
            SessionClientType.Web,
            "Test Device");
    }

    // -------------------------------------------------
    // Assertion helpers
    // -------------------------------------------------

    private static void AssertFailure(
        VerifyLoginOtpResult result,
        string expectedErrorCode)
    {
        Assert.False(result.Succeeded);

        Assert.Equal(
            expectedErrorCode,
            result.ErrorCode);

        Assert.Null(result.VerifiedPhoneE164);
        Assert.Null(result.UserId);
        Assert.False(result.IsNewlyCreated);
        Assert.Null(result.Tokens);
    }

    private static void AssertNoDependenciesCalled(
        TestFixture fixture)
    {
        Assert.Equal(0, fixture.Otp.Calls);
        Assert.Equal(0, fixture.Account.Calls);
        Assert.Equal(0, fixture.Session.Calls);

        Assert.Empty(fixture.CallOrder);
    }

    // -------------------------------------------------
    // Test fixture
    // -------------------------------------------------

    private sealed class TestFixture
    {
        public List<string> CallOrder { get; } = new();

        public FakeOtpAttemptRepository Otp { get; }

        public FakeIdentityAccountService Account { get; }

        public FakeSessionCreationService Session { get; }

        public VerifyLoginOtpHandler Handler { get; }

        public TestFixture()
        {
            Otp = new FakeOtpAttemptRepository(
                CallOrder);

            Account = new FakeIdentityAccountService(
                CallOrder);

            Session = new FakeSessionCreationService(
                CallOrder);

            Handler = new VerifyLoginOtpHandler(
                Otp,
                Account,
                Session);
        }
    }

    // -------------------------------------------------
    // Fake OTP repository
    // -------------------------------------------------

    private sealed class FakeOtpAttemptRepository
        : IOtpAttemptRepository
    {
        private readonly List<string> _callOrder;

        public int Calls { get; private set; }

        public Guid LastChallengeId { get; private set; }

        public string? LastCode { get; private set; }

        public CancellationToken LastCancellationToken
        {
            get;
            private set;
        }

        public Exception? Error { get; set; }

        public Action? BeforeCompletion { get; set; }

        public OtpVerificationOutcome Outcome { get; set; } =
            new(
                OtpVerificationResult.Success,
                VerifiedPhone);

        public FakeOtpAttemptRepository(
            List<string> callOrder)
        {
            _callOrder = callOrder;
        }

        public Task<OtpVerificationOutcome> VerifyAndConsumeAsync(
            Guid challengeId,
            string code,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Calls++;

            _callOrder.Add("OTP");

            LastChallengeId = challengeId;
            LastCode = code;
            LastCancellationToken = cancellationToken;

            if (Error is not null)
            {
                return Task.FromException<OtpVerificationOutcome>(
                    Error);
            }

            BeforeCompletion?.Invoke();

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(Outcome);
        }
    }

    // -------------------------------------------------
    // Fake identity account service
    // -------------------------------------------------

    private sealed class FakeIdentityAccountService
        : IIdentityAccountService
    {
        private readonly List<string> _callOrder;

        public int Calls { get; private set; }

        public string? LastPhone { get; private set; }

        public CancellationToken LastCancellationToken
        {
            get;
            private set;
        }

        public Exception? Error { get; set; }

        public Action? BeforeCompletion { get; set; }

        public IdentityAccountResolutionResult Result
        {
            get;
            set;
        } = new(UserId, true);

        public FakeIdentityAccountService(
            List<string> callOrder)
        {
            _callOrder = callOrder;
        }

        public Task<IdentityAccountResolutionResult>
            GetOrCreateFromVerifiedPhoneAsync(
                string phoneE164,
                CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Calls++;

            _callOrder.Add("Account");

            LastPhone = phoneE164;
            LastCancellationToken = cancellationToken;

            if (Error is not null)
            {
                return Task.FromException<IdentityAccountResolutionResult>(
                    Error);
            }

            BeforeCompletion?.Invoke();

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(Result);
        }
    }

    // -------------------------------------------------
    // Fake session creation service
    // -------------------------------------------------

    private sealed class FakeSessionCreationService
        : ISessionCreationService
    {
        private readonly List<string> _callOrder;

        public int Calls { get; private set; }

        public Guid LastUserId { get; private set; }

        public SessionClientType LastClientType
        {
            get;
            private set;
        }

        public string? LastDeviceName { get; private set; }

        public CancellationToken LastCancellationToken
        {
            get;
            private set;
        }

        public Exception? Error { get; set; }

        public Action? BeforeCompletion { get; set; }

        public SessionCreationResult Result { get; set; } =
            new(
                SessionId,
                "test-access-token",
                NowUtc.AddMinutes(15),
                "test-refresh-token",
                NowUtc.AddDays(30),
                NowUtc.AddDays(90));

        public FakeSessionCreationService(
            List<string> callOrder)
        {
            _callOrder = callOrder;
        }

        public Task<SessionCreationResult> CreateAsync(
            Guid userId,
            SessionClientType clientType,
            string? deviceName,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Calls++;

            _callOrder.Add("Session");

            LastUserId = userId;
            LastClientType = clientType;
            LastDeviceName = deviceName;
            LastCancellationToken = cancellationToken;

            if (Error is not null)
            {
                return Task.FromException<SessionCreationResult>(
                    Error);
            }

            BeforeCompletion?.Invoke();

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(Result);
        }
    }
}