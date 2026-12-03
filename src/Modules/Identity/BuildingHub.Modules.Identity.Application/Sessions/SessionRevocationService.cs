
using BuildingHub.Modules.Identity.Application.Abstractions;

namespace BuildingHub.Modules.Identity.Application.Sessions;

public sealed class SessionRevocationService
    : ISessionRevocationService
{
    private const string LogoutReason = "UserLogout";

    private const string LogoutAllReason = "UserLogoutAll";

    private readonly ISessionRevocationRepository
        _revocationRepository;

    private readonly TimeProvider _timeProvider;

    public SessionRevocationService(
        ISessionRevocationRepository revocationRepository,
        TimeProvider timeProvider)
    {
        _revocationRepository = revocationRepository;
        _timeProvider = timeProvider;
    }

    public async Task<bool> LogoutAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty ||
            sessionId == Guid.Empty)
        {
            return false;
        }

        var nowUtc = _timeProvider
            .GetUtcNow()
            .UtcDateTime;

        return await _revocationRepository.RevokeAsync(
            userId,
            sessionId,
            nowUtc,
            LogoutReason,
            cancellationToken);
    }

    public async Task<int> LogoutAllAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return 0;
        }

        var nowUtc = _timeProvider
            .GetUtcNow()
            .UtcDateTime;

        return await _revocationRepository.RevokeAllAsync(
            userId,
            nowUtc,
            LogoutAllReason,
            cancellationToken);
    }
}
