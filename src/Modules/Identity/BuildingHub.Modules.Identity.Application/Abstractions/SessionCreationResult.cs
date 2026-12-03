namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed class SessionCreationResult
{
    public Guid SessionId { get; }

    public string AccessToken { get; }

    public DateTime AccessTokenExpiresAtUtc { get; }

    public string RefreshToken { get; }

    public DateTime RefreshTokenExpiresAtUtc { get; }

    public DateTime SessionExpiresAtUtc { get; }

    public SessionCreationResult(
        Guid sessionId,
        string accessToken,
        DateTime accessTokenExpiresAtUtc,
        string refreshToken,
        DateTime refreshTokenExpiresAtUtc,
        DateTime sessionExpiresAtUtc)
    {
        SessionId = sessionId;
        AccessToken = accessToken;
        AccessTokenExpiresAtUtc = accessTokenExpiresAtUtc;
        RefreshToken = refreshToken;
        RefreshTokenExpiresAtUtc = refreshTokenExpiresAtUtc;
        SessionExpiresAtUtc = sessionExpiresAtUtc;
    }
}