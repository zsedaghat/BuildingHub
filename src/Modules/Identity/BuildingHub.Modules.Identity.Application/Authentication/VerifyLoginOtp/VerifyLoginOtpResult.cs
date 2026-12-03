using BuildingHub.Modules.Identity.Application.Abstractions;

namespace BuildingHub.Modules.Identity.Application.Authentication.VerifyLoginOtp;

public sealed record VerifyLoginOtpResult(
    bool Succeeded,
    string? ErrorCode = null,
    string? VerifiedPhoneE164 = null,
    Guid? UserId = null,
    bool IsNewlyCreated = false,
    SessionCreationResult? Tokens = null)
{
    public override string ToString()
    {
        return $"{nameof(VerifyLoginOtpResult)} " +
               $"{{ Succeeded = {Succeeded}, " +
               $"ErrorCode = {ErrorCode} }}";
    }
}