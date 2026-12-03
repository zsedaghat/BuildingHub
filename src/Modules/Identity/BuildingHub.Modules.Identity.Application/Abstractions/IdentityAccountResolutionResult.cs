
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed record IdentityAccountResolutionResult(
    Guid UserId,
    bool IsNewlyCreated);
