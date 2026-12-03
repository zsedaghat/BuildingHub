
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface ISessionRevocationService
{
    Task<bool> LogoutAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task<int> LogoutAllAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
