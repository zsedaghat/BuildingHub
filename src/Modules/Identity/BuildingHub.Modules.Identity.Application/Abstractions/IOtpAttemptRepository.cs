
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface IOtpAttemptRepository
{
    Task<OtpVerificationOutcome> VerifyAndConsumeAsync(
        Guid challengeId,
        string code,
        CancellationToken cancellationToken = default);
}
