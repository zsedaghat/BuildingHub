using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Sessions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class RefreshTokenRotationServiceTests
{
    private static readonly DateTime Now =
        new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Created =
        Now.AddDays(-1);

    private static readonly string RawToken =
        new('A', 43);

    private static readonly string NewRawToken =
        new('E', 43);

    private static readonly string OldHash =
        new('a', 64);

    private static readonly string NewHash =
        new('b', 64);

    [Fact]
    public async Task RotateAsync_Should_Rotate_Valid_Token()
    {
        var f = new Fixture();

        var result = await f.Service.RotateAsync(RawToken);

        Assert.True(result.Succeeded);

        Assert.Equal(
            RefreshTokenRotationStatus.Success,
            result.Status);

        var tokens = Assert.IsType<SessionCreationResult>(
            result.Tokens);

        var replacement = Assert.IsType<RefreshToken>(
            f.Repository.Decision!.ReplacementToken);

        Assert.Equal(RawToken, f.Generator.LastRawToken);
        Assert.Equal(OldHash, f.Repository.LastHash);

        Assert.Equal(f.Session.Id, tokens.SessionId);
        Assert.Equal(f.Session.Id, replacement.SessionId);

        Assert.NotEqual(f.Token.Id, replacement.Id);

        Assert.Equal(NewHash, replacement.TokenHash);
        Assert.Equal(NewRawToken, tokens.RefreshToken);
        Assert.Equal("access-token", tokens.AccessToken);

        Assert.Equal(
            Now.AddMinutes(15),
            tokens.AccessTokenExpiresAtUtc);

        Assert.Equal(
            Now.AddDays(30),
            tokens.RefreshTokenExpiresAtUtc);

        Assert.Equal(
            tokens.RefreshTokenExpiresAtUtc,
            replacement.ExpiresAtUtc);

        Assert.Equal(Now, replacement.CreatedAtUtc);
        Assert.Equal(Now, f.Token.ConsumedAtUtc);
        Assert.Equal(Now, f.Session.LastSeenAtUtc);

        Assert.Equal(
            Created.AddDays(90),
            f.Session.AbsoluteExpiresAtUtc);

        Assert.Equal(
            f.Session.AbsoluteExpiresAtUtc,
            tokens.SessionExpiresAtUtc);

        Assert.Equal(
            f.Session.UserId,
            f.Access.LastUserId);

        Assert.Equal(
            f.Session.Id,
            f.Access.LastSessionId);

        Assert.Equal(
            f.Session.AbsoluteExpiresAtUtc,
            f.Access.LastMaximum);

        Assert.Null(f.Session.RevokedAtUtc);
        Assert.Null(replacement.ConsumedAtUtc);
        Assert.Null(replacement.RevokedAtUtc);
        Assert.Null(replacement.ReplacedByTokenId);

        Assert.Equal(1, f.Generator.GenerateCalls);
        Assert.Equal(1, f.Access.Calls);
        Assert.Equal(1, f.Repository.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("short")]
    public async Task RotateAsync_Should_Reject_Malformed_Token(
        string? token)
    {
        var f = new Fixture();

        AssertFailure(
            await f.Service.RotateAsync(token!),
            RefreshTokenRotationStatus.InvalidToken);

        Assert.Equal(0, f.Generator.HashCalls);
        Assert.Equal(0, f.Repository.Calls);

        AssertUnchanged(f);
    }

    [Theory]
    [InlineData('=')]
    [InlineData('+')]
    [InlineData('/')]
    [InlineData(' ')]
    [InlineData('é')]
    public async Task RotateAsync_Should_Reject_Invalid_Character(
        char character)
    {
        var f = new Fixture();

        var invalidToken =
            new string('A', 42) + character;

        AssertFailure(
            await f.Service.RotateAsync(invalidToken),
            RefreshTokenRotationStatus.InvalidToken);

        Assert.Equal(0, f.Generator.HashCalls);
        Assert.Equal(0, f.Repository.Calls);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Unknown_Token()
    {
        var f = new Fixture();

        f.Repository.Found = false;

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.InvalidToken);

        Assert.Equal(1, f.Repository.Calls);
        Assert.Null(f.Repository.Decision);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Revoked_Session()
    {
        var f = new Fixture();

        f.Session.Revoke(Created, "Logout");

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.SessionRevoked);

        Assert.Equal(
            "Logout",
            f.Session.RevocationReason);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Expired_Session()
    {
        var f = new Fixture(
            sessionExpires: Now,
            tokenExpires: Now);

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.SessionExpired);

        AssertUnchanged(f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RotateAsync_Should_Revoke_Session_On_Reuse(
        bool expired)
    {
        var f = new Fixture(
            tokenExpires: expired
                ? Now
                : Now.AddDays(1));

        f.Token.Consume(Created.AddHours(1));

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.ReuseDetected);

        Assert.Equal(
            Now,
            f.Session.RevokedAtUtc);

        Assert.Equal(
            "RefreshTokenReuse",
            f.Session.RevocationReason);

        Assert.Equal(
            Created.AddHours(1),
            f.Token.ConsumedAtUtc);

        Assert.Equal(
            Created,
            f.Session.LastSeenAtUtc);

        Assert.Equal(0, f.Access.Calls);
        Assert.Equal(0, f.Generator.GenerateCalls);

        Assert.Null(
            f.Repository.Decision!.ReplacementToken);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Revoked_Token()
    {
        var f = new Fixture();

        f.Token.Revoke(Created);

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.TokenRevoked);

        Assert.Null(f.Session.RevokedAtUtc);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Expired_Token()
    {
        var f = new Fixture(tokenExpires: Now);

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.TokenExpired);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Cap_Both_Tokens_At_Session_Expiration()
    {
        var expires = Now.AddMinutes(5);

        var f = new Fixture(
            sessionExpires: expires,
            tokenExpires: expires);

        var result =
            await f.Service.RotateAsync(RawToken);

        Assert.True(result.Succeeded);

        var tokens = Assert.IsType<SessionCreationResult>(
            result.Tokens);

        Assert.Equal(
            expires,
            tokens.AccessTokenExpiresAtUtc);

        Assert.Equal(
            expires,
            tokens.RefreshTokenExpiresAtUtc);

        Assert.Equal(
            expires,
            tokens.SessionExpiresAtUtc);

        Assert.Equal(
            expires,
            f.Access.LastMaximum);

        Assert.Equal(
            expires,
            f.Repository.Decision!
                .ReplacementToken!.ExpiresAtUtc);

        Assert.Equal(
            expires,
            f.Session.AbsoluteExpiresAtUtc);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_When_No_Usable_Jwt_Lifetime_Remains()
    {
        var f = new Fixture(
            sessionExpires: Now.AddMilliseconds(500),
            tokenExpires: Now.AddMilliseconds(500));

        f.Access.Error =
            new AccessTokenLifetimeExceededException();

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.SessionExpired);

        Assert.Equal(1, f.Access.Calls);
        Assert.Equal(0, f.Generator.GenerateCalls);

        Assert.Null(f.Token.ConsumedAtUtc);

        Assert.Equal(
            Created,
            f.Session.LastSeenAtUtc);

        Assert.Null(f.Session.RevokedAtUtc);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_AccessToken_Beyond_Session()
    {
        var f = new Fixture();

        f.Access.IgnoreMaximum = true;

        f.Access.Expiration =
            f.Session.AbsoluteExpiresAtUtc.AddSeconds(1);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => f.Service.RotateAsync(RawToken));

        Assert.Null(f.Token.ConsumedAtUtc);

        Assert.Equal(
            Created,
            f.Session.LastSeenAtUtc);

        Assert.Equal(0, f.Generator.GenerateCalls);
    }

    [Fact]
    public async Task RotateAsync_Should_Propagate_Jwt_Failure_Without_Mutation()
    {
        var f = new Fixture();

        var error =
            new InvalidOperationException("JWT failed");

        f.Access.Error = error;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => f.Service.RotateAsync(RawToken));

        Assert.Same(error, exception);

        Assert.Null(f.Token.ConsumedAtUtc);

        Assert.Equal(
            Created,
            f.Session.LastSeenAtUtc);

        Assert.Equal(0, f.Generator.GenerateCalls);
    }

    [Fact]
    public async Task RotateAsync_Should_Propagate_Commit_Failure()
    {
        var f = new Fixture();

        var error =
            new InvalidOperationException("Commit failed");

        f.Repository.AfterDecisionError = error;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => f.Service.RotateAsync(RawToken));

        Assert.Same(error, exception);

        Assert.True(f.Repository.Decision!.Succeeded);
    }

    [Fact]
    public async Task RotateAsync_Should_Not_Return_Tokens_When_Repository_Returns_Failure()
    {
        var f = new Fixture();

        f.Repository.OverrideStatus =
            RefreshTokenRotationStatus.InvalidToken;

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.InvalidToken);

        Assert.True(f.Repository.Decision!.Succeeded);
    }

    [Fact]
    public async Task RotateAsync_Should_Stop_When_Cancelled()
    {
        var f = new Fixture();

        using var cts =
            new CancellationTokenSource();

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => f.Service.RotateAsync(
                RawToken,
                cts.Token));

        Assert.Equal(0, f.Repository.Calls);
        Assert.Equal(0, f.Generator.HashCalls);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Forward_Cancellation_And_Check_After_Lock()
    {
        var f = new Fixture();

        using var cts =
            new CancellationTokenSource();

        f.Repository.BeforeDecision = cts.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => f.Service.RotateAsync(
                RawToken,
                cts.Token));

        Assert.Equal(
            cts.Token,
            f.Repository.LastCancellationToken);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Check_Time_After_Lock()
    {
        var f = new Fixture(
            tokenExpires: Now.AddSeconds(1));

        f.Repository.BeforeDecision =
            () => f.Clock.UtcNow = Now.AddSeconds(1);

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.TokenExpired);

        AssertUnchanged(f);
    }

    [Fact]
    public async Task RotateAsync_Should_Reject_Clock_Rollback()
    {
        var f = new Fixture();

        f.Session.UpdateLastSeenAt(
            Now.AddSeconds(1));

        AssertFailure(
            await f.Service.RotateAsync(RawToken),
            RefreshTokenRotationStatus.InvalidToken);

        Assert.Equal(
            Now.AddSeconds(1),
            f.Session.LastSeenAtUtc);

        Assert.Null(f.Token.ConsumedAtUtc);

        Assert.Equal(0, f.Access.Calls);
        Assert.Equal(0, f.Generator.GenerateCalls);
    }

    // -------------------------------------------------
    // Assertion helpers
    // -------------------------------------------------

    private static void AssertFailure(
        RefreshTokenRotationResult result,
        RefreshTokenRotationStatus status)
    {
        Assert.False(result.Succeeded);
        Assert.Equal(status, result.Status);
        Assert.Null(result.Tokens);
    }

    private static void AssertUnchanged(Fixture f)
    {
        Assert.Null(f.Token.ConsumedAtUtc);

        Assert.Equal(
            Created,
            f.Session.LastSeenAtUtc);

        Assert.Equal(0, f.Access.Calls);
        Assert.Equal(0, f.Generator.GenerateCalls);

        Assert.Null(
            f.Repository.Decision?.ReplacementToken);
    }

    // -------------------------------------------------
    // Test fixture
    // -------------------------------------------------

    private sealed class Fixture
    {
        public UserSession Session { get; }

        public RefreshToken Token { get; }

        public FakeRepository Repository { get; }

        public FakeGenerator Generator { get; } = new();

        public FakeAccessService Access { get; } = new();

        public TestClock Clock { get; } = new();

        public RefreshTokenRotationService Service { get; }

        public Fixture(
            DateTime? sessionExpires = null,
            DateTime? tokenExpires = null)
        {
            Session = UserSession.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                SessionClientType.Web,
                null,
                Created,
                sessionExpires ?? Created.AddDays(90));

            Token = RefreshToken.Create(
                Guid.NewGuid(),
                Session.Id,
                OldHash,
                Created,
                tokenExpires ?? Created.AddDays(30));

            Repository = new FakeRepository(
                new RefreshTokenRotationContext(
                    Session,
                    Token));

            Service = new RefreshTokenRotationService(
                Repository,
                Generator,
                Access,
                new FakePolicy(),
                Clock);
        }
    }

    // -------------------------------------------------
    // Fake rotation repository
    // -------------------------------------------------

    private sealed class FakeRepository(
        RefreshTokenRotationContext context)
        : IRefreshTokenRotationRepository
    {
        public bool Found { get; set; } = true;

        public int Calls { get; private set; }

        public string? LastHash { get; private set; }

        public CancellationToken LastCancellationToken
        {
            get;
            private set;
        }

        public RefreshTokenRotationDecision? Decision
        {
            get;
            private set;
        }

        public Action? BeforeDecision { get; set; }

        public Exception? AfterDecisionError { get; set; }

        public RefreshTokenRotationStatus? OverrideStatus
        {
            get;
            set;
        }

        public Task<RefreshTokenRotationStatus> RotateAsync(
            string currentTokenHash,
            Func<
                RefreshTokenRotationContext,
                RefreshTokenRotationDecision> operation,
            CancellationToken cancellationToken = default)
        {
            Calls++;

            LastHash = currentTokenHash;

            LastCancellationToken = cancellationToken;

            if (!Found)
            {
                return Task.FromResult(
                    RefreshTokenRotationStatus.InvalidToken);
            }

            BeforeDecision?.Invoke();

            Decision = operation(context);

            if (AfterDecisionError is not null)
            {
                return Task.FromException<
                    RefreshTokenRotationStatus>(
                        AfterDecisionError);
            }

            return Task.FromResult(
                OverrideStatus ?? Decision.Status);
        }
    }

    // -------------------------------------------------
    // Fake refresh token generator
    // -------------------------------------------------

    private sealed class FakeGenerator
        : IRefreshTokenGenerator
    {
        public int HashCalls { get; private set; }

        public int GenerateCalls { get; private set; }

        public string? LastRawToken { get; private set; }

        public string Hash(string token)
        {
            HashCalls++;

            LastRawToken = token;

            return OldHash;
        }

        public RefreshTokenResult Generate()
        {
            GenerateCalls++;

            return new RefreshTokenResult(
                NewRawToken,
                NewHash);
        }
    }

    // -------------------------------------------------
    // Fake access token service
    // -------------------------------------------------

    private sealed class FakeAccessService
        : IAccessTokenService
    {
        public int Calls { get; private set; }

        public Guid LastUserId { get; private set; }

        public Guid LastSessionId { get; private set; }

        public DateTime? LastMaximum { get; private set; }

        public DateTime Expiration { get; set; } =
            Now.AddMinutes(15);

        public bool IgnoreMaximum { get; set; }

        public Exception? Error { get; set; }

        public AccessTokenResult Generate(
            Guid userId,
            Guid sessionId,
            DateTime? maximumExpiresAtUtc = null)
        {
            Calls++;

            LastUserId = userId;
            LastSessionId = sessionId;
            LastMaximum = maximumExpiresAtUtc;

            if (Error is not null)
            {
                throw Error;
            }

            var expires = Expiration;

            if (!IgnoreMaximum &&
                maximumExpiresAtUtc is DateTime maximum &&
                maximum < expires)
            {
                expires = maximum;
            }

            return new AccessTokenResult(
                "access-token",
                expires);
        }
    }

    // -------------------------------------------------
    // Fake session policy
    // -------------------------------------------------

    private sealed class FakePolicy
        : ISessionPolicy
    {
        public TimeSpan RefreshTokenLifetime =>
            TimeSpan.FromDays(30);

        public TimeSpan AbsoluteSessionLifetime =>
            TimeSpan.FromDays(90);
    }

    // -------------------------------------------------
    // Controllable time provider
    // -------------------------------------------------

    private sealed class TestClock : TimeProvider
    {
        public DateTime UtcNow { get; set; } = Now;

        public override DateTimeOffset GetUtcNow()
        {
            return new DateTimeOffset(UtcNow);
        }
    }
}