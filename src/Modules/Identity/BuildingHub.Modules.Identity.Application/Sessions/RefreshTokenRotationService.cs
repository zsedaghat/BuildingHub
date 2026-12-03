using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;

namespace BuildingHub.Modules.Identity.Application.Sessions;

public sealed class RefreshTokenRotationService
    : IRefreshTokenRotationService
{
    private const string ReuseRevocationReason =
        "RefreshTokenReuse";

    private readonly IRefreshTokenRotationRepository
        _rotationRepository;

    private readonly IRefreshTokenGenerator
        _refreshTokenGenerator;

    private readonly IAccessTokenService
        _accessTokenService;

    private readonly ISessionPolicy
        _sessionPolicy;

    private readonly TimeProvider
        _timeProvider;

    public RefreshTokenRotationService(
        IRefreshTokenRotationRepository rotationRepository,
        IRefreshTokenGenerator refreshTokenGenerator,
        IAccessTokenService accessTokenService,
        ISessionPolicy sessionPolicy,
        TimeProvider timeProvider)
    {
        _rotationRepository = rotationRepository;
        _refreshTokenGenerator = refreshTokenGenerator;
        _accessTokenService = accessTokenService;
        _sessionPolicy = sessionPolicy;
        _timeProvider = timeProvider;
    }

    public async Task<RefreshTokenRotationResult> RotateAsync(
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsValidTokenFormat(refreshToken))
        {
            return RefreshTokenRotationResult.Failure(
                RefreshTokenRotationStatus.InvalidToken);
        }

        var currentTokenHash =
            _refreshTokenGenerator.Hash(refreshToken);

        SessionCreationResult? issuedTokens = null;

        var status = await _rotationRepository.RotateAsync(
            currentTokenHash,
            context =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                var nowUtc =
                    _timeProvider.GetUtcNow().UtcDateTime;

                var session = context.Session;
                var currentToken = context.CurrentToken;

                // 1. Reject revoked sessions.

                if (session.RevokedAtUtc is not null)
                {
                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.SessionRevoked);
                }

                // 2. Reject expired sessions.

                if (session.AbsoluteExpiresAtUtc <= nowUtc)
                {
                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.SessionExpired);
                }

                // 3. Detect invalid timestamps or clock rollback.

                if (nowUtc < session.CreatedAtUtc ||
                    nowUtc < session.LastSeenAtUtc ||
                    nowUtc < currentToken.CreatedAtUtc)
                {
                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.InvalidToken);
                }

                // 4. Detect refresh token reuse.

                if (currentToken.ConsumedAtUtc is not null)
                {
                    session.Revoke(
                        nowUtc,
                        ReuseRevocationReason);

                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.ReuseDetected);
                }

                // 5. Reject revoked refresh tokens.

                if (currentToken.RevokedAtUtc is not null)
                {
                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.TokenRevoked);
                }

                // 6. Reject expired refresh tokens.

                if (currentToken.ExpiresAtUtc <= nowUtc)
                {
                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.TokenExpired);
                }

                // 7. Calculate replacement token expiration.

                var refreshTokenExpiresAtUtc =
                    nowUtc.Add(
                        _sessionPolicy.RefreshTokenLifetime);

                if (refreshTokenExpiresAtUtc >
                    session.AbsoluteExpiresAtUtc)
                {
                    refreshTokenExpiresAtUtc =
                        session.AbsoluteExpiresAtUtc;
                }

                // 8. Generate the new access token.

                AccessTokenResult accessToken;

                try
                {
                    accessToken = _accessTokenService.Generate(
                        session.UserId,
                        session.Id,
                        session.AbsoluteExpiresAtUtc);
                }
                catch (AccessTokenLifetimeExceededException)
                {
                    return RefreshTokenRotationDecision.Failure(
                        RefreshTokenRotationStatus.SessionExpired);
                }

                // 9. Protect the session expiration invariant.

                if (accessToken.ExpiresAtUtc >
                    session.AbsoluteExpiresAtUtc)
                {
                    throw new InvalidOperationException(
                        "Access token expiration cannot exceed " +
                        "session expiration.");
                }

                // 10. Generate a new refresh token.

                var generatedRefreshToken =
                    _refreshTokenGenerator.Generate();

                var replacementToken = RefreshToken.Create(
                    Guid.NewGuid(),
                    session.Id,
                    generatedRefreshToken.TokenHash,
                    nowUtc,
                    refreshTokenExpiresAtUtc);

                // 11. Consume the current token.

                currentToken.Consume(nowUtc);

                // 12. Update session activity.

                session.UpdateLastSeenAt(nowUtc);

                // 13. Prepare the response.

                issuedTokens = new SessionCreationResult(
                    session.Id,
                    accessToken.Token,
                    accessToken.ExpiresAtUtc,
                    generatedRefreshToken.Token,
                    refreshTokenExpiresAtUtc,
                    session.AbsoluteExpiresAtUtc);

                // 14. Request transactional persistence.

                return RefreshTokenRotationDecision.Success(
                    replacementToken);
            },
            cancellationToken);

        // Return tokens only after successful persistence.

        if (status != RefreshTokenRotationStatus.Success)
        {
            return RefreshTokenRotationResult.Failure(status);
        }

        if (issuedTokens is null)
        {
            throw new InvalidOperationException(
                "Successful rotation must produce new tokens.");
        }

        return RefreshTokenRotationResult.Success(
            issuedTokens);
    }

    private static bool IsValidTokenFormat(string? token)
    {
        if (token is null || token.Length != 43)
        {
            return false;
        }

        foreach (var character in token)
        {
            var isValidCharacter =
                character is >= 'A' and <= 'Z' ||
                character is >= 'a' and <= 'z' ||
                character is >= '0' and <= '9' ||
                character is '-' or '_';

            if (!isValidCharacter)
            {
                return false;
            }
        }

        return true;
    }
}