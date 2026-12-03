
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface ISessionValidationService
{
    Task<bool> IsValidAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);
}
