using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Sessions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class SessionCreationServiceTests
{
    private static readonly DateTime NowUtc =
        new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    private const string RawRefreshToken =
        "test-raw-refresh-token";

    private static readonly string TokenHash =
        new string('a', 64);

    private const string RawAccessToken =
        "test-access-token";

    [Fact]
    public async Task CreateAsync_Should_Create_Session_Successfully()
    {
        var fixture = new TestFixture();
        var userId = Guid.NewGuid();

        var result = await fixture.Service.CreateAsync(
            userId,
            SessionClientType.Web,
            "Test Browser");

        var session = Assert.IsType<UserSession>(
            fixture.Repository.SavedSession);

        var refreshToken = Assert.IsType<RefreshToken>(
            fixture.Repository.SavedRefreshToken);

        Assert.Equal(userId, session.UserId);
        Assert.Equal(SessionClientType.Web, session.ClientType);
        Assert.Equal("Test Browser", session.DeviceName);

        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.NotEqual(Guid.Empty, refreshToken.Id);

        Assert.Equal(session.Id, result.SessionId);
        Assert.Equal(session.Id, refreshToken.SessionId);

        Assert.Equal(NowUtc, session.CreatedAtUtc);
        Assert.Equal(NowUtc, session.LastSeenAtUtc);
        Assert.Equal(NowUtc, refreshToken.CreatedAtUtc);

        Assert.Null(session.RevokedAtUtc);
        Assert.Null(session.RevocationReason);

        Assert.Null(refreshToken.ConsumedAtUtc);
        Assert.Null(refreshToken.RevokedAtUtc);
        Assert.Null(refreshToken.ReplacedByTokenId);

        Assert.Equal(RawAccessToken, result.AccessToken);
        Assert.Equal(RawRefreshToken, result.RefreshToken);

        Assert.Equal(1, fixture.Repository.CallCount);
        Assert.Equal(1, fixture.AccessTokenService.CallCount);
        Assert.Equal(1, fixture.RefreshTokenGenerator.CallCount);
    }

    [Fact]
    public async Task CreateAsync_Should_Calculate_Expiration_Correctly()
    {
        var fixture = new TestFixture();

        var result = await fixture.Service.CreateAsync(
            Guid.NewGuid(),
            SessionClientType.Mobile,
            null);

        Assert.Equal(
            NowUtc.AddMinutes(15),
            result.AccessTokenExpiresAtUtc);

        Assert.Equal(
            NowUtc.AddDays(30),
            result.RefreshTokenExpiresAtUtc);

        Assert.Equal(
            NowUtc.AddDays(90),
            result.SessionExpiresAtUtc);

        Assert.Equal(
            result.SessionExpiresAtUtc,
            fixture.Repository.SavedSession!
                .AbsoluteExpiresAtUtc);

        Assert.Equal(
            result.RefreshTokenExpiresAtUtc,
            fixture.Repository.SavedRefreshToken!
                .ExpiresAtUtc);
    }

    [Fact]
    public async Task CreateAsync_Should_Persist_Hash_Not_Raw_RefreshToken()
    {
        var fixture = new TestFixture();

        var result = await fixture.Service.CreateAsync(
            Guid.NewGuid(),
            SessionClientType.Web,
            null);

        var savedToken =
            fixture.Repository.SavedRefreshToken!;

        Assert.Equal(TokenHash, savedToken.TokenHash);

        Assert.Equal(
            RawRefreshToken,
            result.RefreshToken);

        Assert.NotEqual(
            result.RefreshToken,
            savedToken.TokenHash);
    }

    [Fact]
    public async Task CreateAsync_Should_Generate_AccessToken_For_Correct_User_And_Session()
    {
        var fixture = new TestFixture();
        var userId = Guid.NewGuid();

        var result = await fixture.Service.CreateAsync(
            userId,
            SessionClientType.Web,
            null);

        Assert.Equal(
            userId,
            fixture.AccessTokenService.LastUserId);

        Assert.Equal(
            result.SessionId,
            fixture.AccessTokenService.LastSessionId);

        Assert.Equal(
            result.SessionId,
            fixture.Repository.SavedSession!.Id);
    }

    [Fact]
    public async Task CreateAsync_Should_Cap_RefreshToken_Expiration()
    {
        var fixture = new TestFixture(
            refreshTokenLifetime: TimeSpan.FromDays(100),
            absoluteSessionLifetime: TimeSpan.FromDays(90));

        var result = await fixture.Service.CreateAsync(
            Guid.NewGuid(),
            SessionClientType.Web,
            null);

        Assert.Equal(
            NowUtc.AddDays(90),
            result.RefreshTokenExpiresAtUtc);

        Assert.Equal(
            result.SessionExpiresAtUtc,
            result.RefreshTokenExpiresAtUtc);

        Assert.Equal(
            result.RefreshTokenExpiresAtUtc,
            fixture.Repository.SavedRefreshToken!
                .ExpiresAtUtc);
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_AccessToken_Expiration_Beyond_Session()
    {
        var fixture = new TestFixture(
            accessTokenLifetime: TimeSpan.FromDays(100));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.CreateAsync(
                Guid.NewGuid(),
                SessionClientType.Web,
                null));

        Assert.Equal(0, fixture.Repository.CallCount);

        Assert.Null(fixture.Repository.SavedSession);
        Assert.Null(fixture.Repository.SavedRefreshToken);
    }

    [Fact]
    public async Task CreateAsync_Should_Not_Persist_When_AccessToken_Generation_Fails()
    {
        var fixture = new TestFixture();

        var expectedException =
            new InvalidOperationException(
                "JWT generation failed.");

        fixture.AccessTokenService.ExceptionToThrow =
            expectedException;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.Service.CreateAsync(
                    Guid.NewGuid(),
                    SessionClientType.Web,
                    null));

        Assert.Same(expectedException, exception);

        Assert.Equal(0, fixture.Repository.CallCount);

        Assert.Null(fixture.Repository.SavedSession);
        Assert.Null(fixture.Repository.SavedRefreshToken);
    }

    [Fact]
    public async Task CreateAsync_Should_Propagate_Repository_Failure()
    {
        var fixture = new TestFixture();

        var expectedException =
            new InvalidOperationException(
                "Persistence failed.");

        fixture.Repository.ExceptionToThrow =
            expectedException;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.Service.CreateAsync(
                    Guid.NewGuid(),
                    SessionClientType.Web,
                    null));

        Assert.Same(expectedException, exception);

        Assert.Equal(1, fixture.Repository.CallCount);

        Assert.Null(fixture.Repository.SavedSession);
        Assert.Null(fixture.Repository.SavedRefreshToken);
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Empty_UserId()
    {
        var fixture = new TestFixture();

        await Assert.ThrowsAsync<ArgumentException>(
            () => fixture.Service.CreateAsync(
                Guid.Empty,
                SessionClientType.Web,
                null));

        AssertNoSideEffects(fixture);
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Invalid_ClientType()
    {
        var fixture = new TestFixture();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => fixture.Service.CreateAsync(
                Guid.NewGuid(),
                (SessionClientType)999,
                null));

        AssertNoSideEffects(fixture);
    }

    [Fact]
    public async Task CreateAsync_Should_Reject_Invalid_DeviceName()
    {
        var fixture = new TestFixture();

        var deviceName = new string('a', 101);

        await Assert.ThrowsAsync<ArgumentException>(
            () => fixture.Service.CreateAsync(
                Guid.NewGuid(),
                SessionClientType.Web,
                deviceName));

        AssertNoSideEffects(fixture);
    }

    [Fact]
    public async Task CreateAsync_Should_Stop_When_Request_Is_Cancelled()
    {
        var fixture = new TestFixture();

        using var cancellationSource =
            new CancellationTokenSource();

        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Service.CreateAsync(
                Guid.NewGuid(),
                SessionClientType.Web,
                null,
                cancellationSource.Token));

        AssertNoSideEffects(fixture);
    }

    [Fact]
    public async Task CreateAsync_Should_Forward_CancellationToken_To_Repository()
    {
        var fixture = new TestFixture();

        using var cancellationSource =
            new CancellationTokenSource();

        await fixture.Service.CreateAsync(
            Guid.NewGuid(),
            SessionClientType.Web,
            null,
            cancellationSource.Token);

        Assert.Equal(
            cancellationSource.Token,
            fixture.Repository.LastCancellationToken);
    }

    [Fact]
    public async Task CreateAsync_Should_Create_Independent_Sessions_For_Same_User()
    {
        var fixture = new TestFixture();
        var userId = Guid.NewGuid();

        var firstResult = await fixture.Service.CreateAsync(
            userId,
            SessionClientType.Web,
            "Browser");

        var firstSession =
            fixture.Repository.SavedSession!;

        var firstToken =
            fixture.Repository.SavedRefreshToken!;

        var secondResult = await fixture.Service.CreateAsync(
            userId,
            SessionClientType.Mobile,
            "Mobile");

        var secondSession =
            fixture.Repository.SavedSession!;

        var secondToken =
            fixture.Repository.SavedRefreshToken!;

        Assert.NotEqual(
            firstResult.SessionId,
            secondResult.SessionId);

        Assert.NotEqual(
            firstToken.Id,
            secondToken.Id);

        Assert.Equal(userId, firstSession.UserId);
        Assert.Equal(userId, secondSession.UserId);

        Assert.Equal(
            SessionClientType.Web,
            firstSession.ClientType);

        Assert.Equal(
            SessionClientType.Mobile,
            secondSession.ClientType);

        Assert.Equal(firstSession.Id, firstToken.SessionId);
        Assert.Equal(secondSession.Id, secondToken.SessionId);

        Assert.Equal(2, fixture.Repository.CallCount);
    }

    [Fact]
    public async Task CreateAsync_Should_Forward_Maximum_Expiration_To_AccessTokenService()
    {
        var fixture = new TestFixture();

        var result = await fixture.Service.CreateAsync(
            Guid.NewGuid(),
            SessionClientType.Web,
            null);

        Assert.Equal(
            NowUtc.AddDays(90),
            fixture.AccessTokenService.LastMaximumExpiresAtUtc);

        Assert.Equal(
            result.SessionExpiresAtUtc,
            fixture.AccessTokenService.LastMaximumExpiresAtUtc);

        Assert.Equal(
            fixture.Repository.SavedSession!.AbsoluteExpiresAtUtc,
            fixture.AccessTokenService.LastMaximumExpiresAtUtc);
    }

    [Fact]
    public async Task CreateAsync_Should_Cap_AccessToken_For_Short_Session()
    {
        var fixture = new TestFixture(
            refreshTokenLifetime: TimeSpan.FromDays(30),
            absoluteSessionLifetime: TimeSpan.FromMinutes(5));

        fixture.AccessTokenService.RespectMaximumExpiration = true;

        var result = await fixture.Service.CreateAsync(
            Guid.NewGuid(),
            SessionClientType.Web,
            null);

        var expectedExpiration = NowUtc.AddMinutes(5);

        Assert.Equal(expectedExpiration, result.AccessTokenExpiresAtUtc);
        Assert.Equal(expectedExpiration, result.RefreshTokenExpiresAtUtc);
        Assert.Equal(expectedExpiration, result.SessionExpiresAtUtc);
        Assert.Equal(
            expectedExpiration,
            fixture.AccessTokenService.LastMaximumExpiresAtUtc);

        Assert.Equal(
            expectedExpiration,
            fixture.Repository.SavedSession!.AbsoluteExpiresAtUtc);

        Assert.Equal(
            expectedExpiration,
            fixture.Repository.SavedRefreshToken!.ExpiresAtUtc);

        Assert.Equal(1, fixture.Repository.CallCount);
    }

    private static void AssertNoSideEffects(
        TestFixture fixture)
    {
        Assert.Equal(0, fixture.Repository.CallCount);

        Assert.Equal(
            0,
            fixture.RefreshTokenGenerator.CallCount);

        Assert.Equal(
            0,
            fixture.AccessTokenService.CallCount);

        Assert.Null(fixture.Repository.SavedSession);
        Assert.Null(fixture.Repository.SavedRefreshToken);
    }

    private sealed class TestFixture
    {
        public FakeSessionRepository Repository { get; }

        public FakeRefreshTokenGenerator RefreshTokenGenerator
        {
            get;
        }

        public FakeAccessTokenService AccessTokenService
        {
            get;
        }

        public SessionCreationService Service { get; }

        public TestFixture(
            TimeSpan? refreshTokenLifetime = null,
            TimeSpan? absoluteSessionLifetime = null,
            TimeSpan? accessTokenLifetime = null)
        {
            Repository = new FakeSessionRepository();

            RefreshTokenGenerator =
                new FakeRefreshTokenGenerator();

            AccessTokenService =
                new FakeAccessTokenService(
                    NowUtc.Add(
                        accessTokenLifetime ??
                        TimeSpan.FromMinutes(15)));

            var sessionPolicy = new FakeSessionPolicy(
                refreshTokenLifetime ??
                    TimeSpan.FromDays(30),
                absoluteSessionLifetime ??
                    TimeSpan.FromDays(90));

            var timeProvider =
                new FixedTimeProvider(
                    new DateTimeOffset(NowUtc));

            Service = new SessionCreationService(
                Repository,
                RefreshTokenGenerator,
                AccessTokenService,
                sessionPolicy,
                timeProvider);
        }
    }

    private sealed class FakeSessionRepository
        : ISessionRepository
    {
        public UserSession? SavedSession { get; private set; }

        public RefreshToken? SavedRefreshToken
        {
            get;
            private set;
        }

        public int CallCount { get; private set; }

        public CancellationToken LastCancellationToken
        {
            get;
            private set;
        }

        public Exception? ExceptionToThrow { get; set; }

        public Task CreateAsync(
            UserSession session,
            RefreshToken refreshToken,
            CancellationToken cancellationToken = default)
        {
            CallCount++;

            LastCancellationToken = cancellationToken;

            cancellationToken.ThrowIfCancellationRequested();

            if (ExceptionToThrow is not null)
            {
                return Task.FromException(ExceptionToThrow);
            }

            SavedSession = session;
            SavedRefreshToken = refreshToken;

            return Task.CompletedTask;
        }

        public Task<UserSession?> GetByIdAsync(
    Guid sessionId,
    CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            UserSession? result =
                SavedSession?.Id == sessionId
                    ? SavedSession
                    : null;

            return Task.FromResult(result);
        }
    }

    private sealed class FakeRefreshTokenGenerator
        : IRefreshTokenGenerator
    {
        public int CallCount { get; private set; }

        public RefreshTokenResult Generate()
        {
            CallCount++;

            return new RefreshTokenResult(
                RawRefreshToken,
                TokenHash);
        }

        public string Hash(string token)
        {
            throw new NotSupportedException(
                "Hash is not used during session creation.");
        }
    }

    private sealed class FakeAccessTokenService
        : IAccessTokenService
    {
        private readonly DateTime _expiresAtUtc;

        public int CallCount { get; private set; }

        public Guid LastUserId { get; private set; }

        public Guid LastSessionId { get; private set; }

        public DateTime? LastMaximumExpiresAtUtc { get; private set; }

        public bool RespectMaximumExpiration { get; set; }

        public Exception? ExceptionToThrow { get; set; }

        public FakeAccessTokenService(
            DateTime expiresAtUtc)
        {
            _expiresAtUtc = expiresAtUtc;
        }

        public AccessTokenResult Generate(
            Guid userId,
            Guid sessionId,
            DateTime? maximumExpiresAtUtc = null)
        {
            CallCount++;

            LastUserId = userId;
            LastSessionId = sessionId;
            LastMaximumExpiresAtUtc = maximumExpiresAtUtc;

            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            var expiresAtUtc = _expiresAtUtc;

            if (RespectMaximumExpiration &&
                maximumExpiresAtUtc.HasValue &&
                maximumExpiresAtUtc.Value < expiresAtUtc)
            {
                expiresAtUtc = maximumExpiresAtUtc.Value;
            }

            return new AccessTokenResult(
                RawAccessToken,
                expiresAtUtc);
        }
    }

    private sealed class FakeSessionPolicy
        : ISessionPolicy
    {
        public TimeSpan RefreshTokenLifetime { get; }

        public TimeSpan AbsoluteSessionLifetime { get; }

        public FakeSessionPolicy(
            TimeSpan refreshTokenLifetime,
            TimeSpan absoluteSessionLifetime)
        {
            RefreshTokenLifetime =
                refreshTokenLifetime;

            AbsoluteSessionLifetime =
                absoluteSessionLifetime;
        }
    }

    private sealed class FixedTimeProvider
        : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(
            DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }
    }
}
