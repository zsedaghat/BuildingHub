
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed record OtpVerificationOutcome(
    OtpVerificationResult Result,
    string? VerifiedPhoneE164 = null);
