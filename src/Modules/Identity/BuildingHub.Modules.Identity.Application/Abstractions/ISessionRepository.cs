
using BuildingHub.Modules.Identity.Domain.Entities;

namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface ISessionRepository
{
    Task CreateAsync(
        UserSession session,
        RefreshToken refreshToken,
        CancellationToken cancellationToken = default);

    Task<UserSession?> GetByIdAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default);
}
