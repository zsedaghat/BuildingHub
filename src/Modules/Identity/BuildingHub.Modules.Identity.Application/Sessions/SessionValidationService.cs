
using BuildingHub.Modules.Identity.Application.Abstractions;

namespace BuildingHub.Modules.Identity.Application.Sessions;

public sealed class SessionValidationService
    : ISessionValidationService
{
    private readonly ISessionRepository _sessionRepository;
    private readonly TimeProvider _timeProvider;

    public SessionValidationService(
        ISessionRepository sessionRepository,
        TimeProvider timeProvider)
    {
        _sessionRepository = sessionRepository;
        _timeProvider = timeProvider;
    }

    public async Task<bool> IsValidAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty ||
            sessionId == Guid.Empty)
        {
            return false;
        }

        var session = await _sessionRepository.GetByIdAsync(
            sessionId,
            cancellationToken);

        if (session is null)
        {
            return false;
        }

        if (session.UserId != userId)
        {
            return false;
        }

        var nowUtc = _timeProvider
            .GetUtcNow()
            .UtcDateTime;

        return session.IsActiveAt(nowUtc);
    }
}
