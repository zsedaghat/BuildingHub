
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface IIdentityAccountService
{
    Task<IdentityAccountResolutionResult> GetOrCreateFromVerifiedPhoneAsync(
        string phoneE164,
        CancellationToken cancellationToken = default);
}
