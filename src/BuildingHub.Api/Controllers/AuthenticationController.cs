
using BuildingHub.Api.Contracts.Authentication;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Authentication.RequestLoginOtp;
using BuildingHub.Modules.Identity.Application.Authentication.VerifyLoginOtp;
using BuildingHub.Modules.Identity.Application.Sessions;
using BuildingHub.Modules.Identity.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BuildingHub.Api.Controllers;

[ApiController]
[Route("api/auth")]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class AuthenticationController : ControllerBase
{
    private readonly ISender _sender;
    private readonly IRefreshTokenRotationService _refreshTokenRotationService;
    private readonly ISessionRevocationService _sessionRevocationService;

    public AuthenticationController(
     ISender sender,
     IRefreshTokenRotationService refreshTokenRotationService,
     ISessionRevocationService sessionRevocationService)
    {
        _sender = sender;
        _refreshTokenRotationService = refreshTokenRotationService;
        _sessionRevocationService = sessionRevocationService;
    }

    [AllowAnonymous]
    [HttpPost("otp/request")]
    [ProducesResponseType(
        typeof(RequestLoginOtpResponse),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        typeof(ValidationProblemDetails),
        StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RequestLoginOtpResponse>>
        RequestLoginOtp(
            [FromBody] RequestLoginOtpRequest request,
            CancellationToken cancellationToken)
    {
        var command = new RequestLoginOtpCommand(
            request.PhoneE164);

        var result = await _sender.Send(
            command,
            cancellationToken);

        var response = new RequestLoginOtpResponse(
            Accepted: result.Accepted,
            ChallengeId: result.ChallengeId,
            RetryAfterSeconds: result.RetryAfterSeconds);

        return Ok(response);
    }

    [AllowAnonymous]
    [HttpPost("otp/verify")]
    [ProducesResponseType(
        typeof(VerifyLoginOtpResponse),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<VerifyLoginOtpResponse>>
        VerifyLoginOtp(
            [FromBody] VerifyLoginOtpRequest request,
            CancellationToken cancellationToken)
    {
        if (request.ChallengeId == Guid.Empty)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid request",
                detail: "Challenge ID is required.");
        }

        var clientType = request.ClientType switch
        {
            1 => SessionClientType.Web,
            2 => SessionClientType.Mobile,
            _ => (SessionClientType?)null
        };

        if (clientType is null)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid request",
                detail: "Client type is invalid.");
        }

        var command = new VerifyLoginOtpCommand(
            ChallengeId: request.ChallengeId,
            Code: request.Code,
            ClientType: clientType.Value,
            DeviceName: request.DeviceName);

        var result = await _sender.Send(
            command,
            cancellationToken);

        if (!result.Succeeded)
        {
            return result.ErrorCode switch
            {
                "InvalidChallengeId"
                    or "InvalidClientType"
                    or "InvalidDeviceName"
                    => Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Invalid request",
                        detail: "The login request is invalid."),

                "InvalidCode"
                    or "InvalidOrExpiredOtp"
                    => Problem(
                        statusCode: StatusCodes.Status401Unauthorized,
                        title: "Authentication failed",
                        detail: "The verification code is invalid or expired."),

                _ => Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Internal server error",
                    detail: "The login could not be completed.")
            };
        }

        if (result.UserId is null ||
            result.UserId == Guid.Empty ||
            result.Tokens is null)
        {
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Internal server error",
                detail: "The login could not be completed.");
        }

        var tokens = result.Tokens;

        var response = new VerifyLoginOtpResponse(
            UserId: result.UserId.Value,
            IsNewlyCreated: result.IsNewlyCreated,
            SessionId: tokens.SessionId,
            AccessToken: tokens.AccessToken,
            AccessTokenExpiresAtUtc: tokens.AccessTokenExpiresAtUtc,
            RefreshToken: tokens.RefreshToken,
            RefreshTokenExpiresAtUtc: tokens.RefreshTokenExpiresAtUtc,
            SessionExpiresAtUtc: tokens.SessionExpiresAtUtc);

        return Ok(response);
    }

    // ==========================================
    // Refresh Token
    // ==========================================

    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(
        typeof(RefreshTokenResponse),
        StatusCodes.Status200OK)]
    [ProducesResponseType(
        typeof(ValidationProblemDetails),
        StatusCodes.Status400BadRequest)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<RefreshTokenResponse>>
        Refresh(
            [FromBody] RefreshTokenRequest request,
            CancellationToken cancellationToken)
    {
        var result = await _refreshTokenRotationService
            .RotateAsync(
                request.RefreshToken,
                cancellationToken);

        if (!result.Succeeded || result.Tokens is null)
        {
            return result.Status switch
            {
                RefreshTokenRotationStatus.InvalidToken
                    or RefreshTokenRotationStatus.TokenExpired
                    or RefreshTokenRotationStatus.TokenRevoked
                    or RefreshTokenRotationStatus.SessionExpired
                    or RefreshTokenRotationStatus.SessionRevoked
                    or RefreshTokenRotationStatus.ReuseDetected
                    => Problem(
                        statusCode: StatusCodes.Status401Unauthorized,
                        title: "Authentication failed",
                        detail: "The refresh token is invalid or expired."),

                _ => Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Internal server error",
                    detail: "The session could not be refreshed.")
            };
        }

        var tokens = result.Tokens;

        var response = new RefreshTokenResponse(
            SessionId: tokens.SessionId,
            AccessToken: tokens.AccessToken,
            AccessTokenExpiresAtUtc: tokens.AccessTokenExpiresAtUtc,
            RefreshToken: tokens.RefreshToken,
            RefreshTokenExpiresAtUtc: tokens.RefreshTokenExpiresAtUtc,
            SessionExpiresAtUtc: tokens.SessionExpiresAtUtc);

        return Ok(response);
    }


    // ==========================================
    // Logout - Current Device
    // ==========================================

    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(
        CancellationToken cancellationToken)
    {
        if (!TryGetAuthenticatedUserId(out var userId) ||
            !TryGetAuthenticatedSessionId(out var sessionId))
        {
            return Unauthorized();
        }

        await _sessionRevocationService.LogoutAsync(
            userId,
            sessionId,
            cancellationToken);

        return NoContent();
    }

    // ==========================================
    // Logout All Devices
    // ==========================================

    [Authorize]
    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> LogoutAll(
        CancellationToken cancellationToken)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        await _sessionRevocationService.LogoutAllAsync(
            userId,
            cancellationToken);

        return NoContent();
    }

    // ==========================================
    // Authentication Claims Helpers
    // ==========================================

    private bool TryGetAuthenticatedUserId(
        out Guid userId)
    {
        return Guid.TryParse(
                   User.FindFirst("sub")?.Value,
                   out userId)
               && userId != Guid.Empty;
    }

    private bool TryGetAuthenticatedSessionId(
        out Guid sessionId)
    {
        return Guid.TryParse(
                   User.FindFirst("sid")?.Value,
                   out sessionId)
               && sessionId != Guid.Empty;
    }

}
