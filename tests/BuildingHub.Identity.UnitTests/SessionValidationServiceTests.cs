
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Sessions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class SessionValidationServiceTests
{
    private static readonly DateTime NowUtc =
        new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task IsValidAsync_WithActiveSession_ShouldReturnTrue()
    {
        var userId = Guid.NewGuid();

        var session = CreateSession(userId);

        var fixture = new TestFixture(session);

        var result = await fixture.Service.IsValidAsync(
            userId,
            session.Id);

        Assert.True(result);
        Assert.Equal(1, fixture.Repository.CallCount);
    }

    [Fact]
    public async Task IsValidAsync_WithUnknownSession_ShouldReturnFalse()
    {
        var fixture = new TestFixture(null);

        var result = await fixture.Service.IsValidAsync(
            Guid.NewGuid(),
            Guid.NewGuid());

        Assert.False(result);
        Assert.Equal(1, fixture.Repository.CallCount);
    }

    [Fact]
    public async Task IsValidAsync_WithDifferentUserId_ShouldReturnFalse()
    {
        var session = CreateSession(Guid.NewGuid());

        var fixture = new TestFixture(session);

        var result = await fixture.Service.IsValidAsync(
            Guid.NewGuid(),
            session.Id);

        Assert.False(result);
    }

    [Fact]
    public async Task IsValidAsync_WithRevokedSession_ShouldReturnFalse()
    {
        var userId = Guid.NewGuid();

        var session = CreateSession(userId);

        session.Revoke(
            NowUtc.AddMinutes(-1),
            "UserLogout");

        var fixture = new TestFixture(session);

        var result = await fixture.Service.IsValidAsync(
            userId,
            session.Id);

        Assert.False(result);
    }

    [Fact]
    public async Task IsValidAsync_WithExpiredSession_ShouldReturnFalse()
    {
        var userId = Guid.NewGuid();

        var session = UserSession.Create(
            Guid.NewGuid(),
            userId,
            SessionClientType.Web,
            "Test Browser",
            NowUtc.AddDays(-2),
            NowUtc.AddMinutes(-1));

        var fixture = new TestFixture(session);

        var result = await fixture.Service.IsValidAsync(
            userId,
            session.Id);

        Assert.False(result);
    }

    [Fact]
    public async Task IsValidAsync_WithEmptyIds_ShouldReturnFalseWithoutRepositoryCall()
    {
        var fixture = new TestFixture(null);

        var result = await fixture.Service.IsValidAsync(
            Guid.Empty,
            Guid.Empty);

        Assert.False(result);
        Assert.Equal(0, fixture.Repository.CallCount);
    }

    [Fact]
    public async Task IsValidAsync_WhenCancelled_ShouldThrowOperationCanceledException()
    {
        var session = CreateSession(Guid.NewGuid());

        var fixture = new TestFixture(session);

        using var cancellationSource =
            new CancellationTokenSource();

        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Service.IsValidAsync(
                session.UserId,
                session.Id,
                cancellationSource.Token));

        Assert.Equal(0, fixture.Repository.CallCount);
    }

    private static UserSession CreateSession(Guid userId)
    {
        return UserSession.Create(
            Guid.NewGuid(),
            userId,
            SessionClientType.Web,
            "Test Browser",
            NowUtc.AddDays(-1),
            NowUtc.AddDays(30));
    }

    private sealed class TestFixture
    {
        public FakeSessionRepository Repository { get; }

        public SessionValidationService Service { get; }

        public TestFixture(UserSession? session)
        {
            Repository = new FakeSessionRepository(session);

            Service = new SessionValidationService(
                Repository,
                new FixedTimeProvider(NowUtc));
        }
    }

    private sealed class FakeSessionRepository
        : ISessionRepository
    {
        private readonly UserSession? _session;

        public int CallCount { get; private set; }

        public FakeSessionRepository(UserSession? session)
        {
            _session = session;
        }

        public Task CreateAsync(
            UserSession session,
            RefreshToken refreshToken,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<UserSession?> GetByIdAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CallCount++;

            UserSession? result =
                _session?.Id == sessionId
                    ? _session
                    : null;

            return Task.FromResult(result);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTime _utcNow;

        public FixedTimeProvider(DateTime utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return new DateTimeOffset(_utcNow);
        }
    }
}
