namespace BuildingHub.Api.Contracts.Authentication;

public sealed record VerifyLoginOtpResponse(
    Guid UserId,
    bool IsNewlyCreated,
    Guid SessionId,
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    DateTime SessionExpiresAtUtc)
{
    public string TokenType => "Bearer";

    public override string ToString()
    {
        return nameof(VerifyLoginOtpResponse);
    }
}