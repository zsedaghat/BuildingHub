using BuildingHub.Modules.Identity.Domain.Enums;

namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface ISessionCreationService
{
    Task<SessionCreationResult> CreateAsync(
        Guid userId,
        SessionClientType clientType,
        string? deviceName,
        CancellationToken cancellationToken = default);
}