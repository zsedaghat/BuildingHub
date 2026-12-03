using BuildingHub.Modules.Identity.Application.Abstractions;
using MediatR;

namespace BuildingHub.Modules.Identity.Application.Authentication.VerifyLoginOtp;

public sealed class VerifyLoginOtpHandler
    : IRequestHandler<VerifyLoginOtpCommand, VerifyLoginOtpResult>
{
    private readonly IOtpAttemptRepository _otpAttemptRepository;
    private readonly IIdentityAccountService _identityAccountService;
    private readonly ISessionCreationService _sessionCreationService;

    public VerifyLoginOtpHandler(
        IOtpAttemptRepository otpAttemptRepository,
        IIdentityAccountService identityAccountService,
        ISessionCreationService sessionCreationService)
    {
        _otpAttemptRepository = otpAttemptRepository;
        _identityAccountService = identityAccountService;
        _sessionCreationService = sessionCreationService;
    }

    public async Task<VerifyLoginOtpResult> Handle(
        VerifyLoginOtpCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        // 1. Validate request before consuming OTP.

        if (request.ChallengeId == Guid.Empty)
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "InvalidChallengeId");
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "InvalidCode");
        }

        if (!Enum.IsDefined(request.ClientType))
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "InvalidClientType");
        }

        if (request.DeviceName?.Length > 100)
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "InvalidDeviceName");
        }

        // 2. Verify and consume OTP.

        var outcome = await _otpAttemptRepository
            .VerifyAndConsumeAsync(
                request.ChallengeId,
                request.Code,
                cancellationToken);

        if (outcome.Result == OtpVerificationResult.InvalidCode)
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "InvalidCode");
        }

        if (outcome.Result != OtpVerificationResult.Success)
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "InvalidOrExpiredOtp");
        }

        if (string.IsNullOrWhiteSpace(outcome.VerifiedPhoneE164))
        {
            return new VerifyLoginOtpResult(
                Succeeded: false,
                ErrorCode: "VerificationContextUnavailable");
        }

        // 3. Resolve existing account or create a new one.

        var account = await _identityAccountService
            .GetOrCreateFromVerifiedPhoneAsync(
                outcome.VerifiedPhoneE164,
                cancellationToken);

        // 4. Create session and issue tokens.

        var tokens = await _sessionCreationService
            .CreateAsync(
                account.UserId,
                request.ClientType,
                request.DeviceName,
                cancellationToken);

        // 5. Return successful login result.

        return new VerifyLoginOtpResult(
            Succeeded: true,
            VerifiedPhoneE164: outcome.VerifiedPhoneE164,
            UserId: account.UserId,
            IsNewlyCreated: account.IsNewlyCreated,
            Tokens: tokens);
    }
}