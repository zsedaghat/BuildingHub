using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Domain.Enums;

namespace BuildingHub.Modules.Identity.Application.Sessions;

public sealed class SessionCreationService
    : ISessionCreationService
{
    private readonly ISessionRepository _sessionRepository;
    private readonly IRefreshTokenGenerator _refreshTokenGenerator;
    private readonly IAccessTokenService _accessTokenService;
    private readonly ISessionPolicy _sessionPolicy;
    private readonly TimeProvider _timeProvider;

    public SessionCreationService(
        ISessionRepository sessionRepository,
        IRefreshTokenGenerator refreshTokenGenerator,
        IAccessTokenService accessTokenService,
        ISessionPolicy sessionPolicy,
        TimeProvider timeProvider)
    {
        _sessionRepository = sessionRepository;
        _refreshTokenGenerator = refreshTokenGenerator;
        _accessTokenService = accessTokenService;
        _sessionPolicy = sessionPolicy;
        _timeProvider = timeProvider;
    }

    public async Task<SessionCreationResult> CreateAsync(
        Guid userId,
        SessionClientType clientType,
        string? deviceName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var nowUtc =
            _timeProvider.GetUtcNow().UtcDateTime;

        var sessionId = Guid.NewGuid();

        var sessionExpiresAtUtc =
            nowUtc.Add(
                _sessionPolicy.AbsoluteSessionLifetime);

        var refreshTokenExpiresAtUtc =
            nowUtc.Add(
                _sessionPolicy.RefreshTokenLifetime);

        if (refreshTokenExpiresAtUtc >
            sessionExpiresAtUtc)
        {
            refreshTokenExpiresAtUtc =
                sessionExpiresAtUtc;
        }

        var session = UserSession.Create(
            sessionId,
            userId,
            clientType,
            deviceName,
            nowUtc,
            sessionExpiresAtUtc);

        var generatedRefreshToken =
            _refreshTokenGenerator.Generate();

        var refreshToken = RefreshToken.Create(
            Guid.NewGuid(),
            sessionId,
            generatedRefreshToken.TokenHash,
            nowUtc,
            refreshTokenExpiresAtUtc);

        var accessToken = _accessTokenService.Generate(
            userId,
            sessionId,
            sessionExpiresAtUtc);

        if (accessToken.ExpiresAtUtc >
            sessionExpiresAtUtc)
        {
            throw new InvalidOperationException(
                "Access token expiration cannot exceed session expiration.");
        }

        var result = new SessionCreationResult(
            sessionId,
            accessToken.Token,
            accessToken.ExpiresAtUtc,
            generatedRefreshToken.Token,
            refreshTokenExpiresAtUtc,
            sessionExpiresAtUtc);

        await _sessionRepository.CreateAsync(
            session,
            refreshToken,
            cancellationToken);

        return result;
    }
}