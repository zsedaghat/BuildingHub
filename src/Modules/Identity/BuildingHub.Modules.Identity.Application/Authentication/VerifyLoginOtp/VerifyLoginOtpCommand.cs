using BuildingHub.Modules.Identity.Domain.Enums;
using MediatR;

namespace BuildingHub.Modules.Identity.Application.Authentication.VerifyLoginOtp;

public sealed record VerifyLoginOtpCommand(
    Guid ChallengeId,
    string Code,
    SessionClientType ClientType,
    string? DeviceName = null
) : IRequest<VerifyLoginOtpResult>;