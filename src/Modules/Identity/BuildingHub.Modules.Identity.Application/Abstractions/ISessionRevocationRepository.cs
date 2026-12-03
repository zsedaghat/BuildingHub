
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface ISessionRevocationRepository
{
    Task<bool> RevokeAsync(
        Guid userId,
        Guid sessionId,
        DateTime nowUtc,
        string reason,
        CancellationToken cancellationToken = default);

    Task<int> RevokeAllAsync(
        Guid userId,
        DateTime nowUtc,
        string reason,
        CancellationToken cancellationToken = default);
}
