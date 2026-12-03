namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed class RefreshTokenResult
{
    public string Token { get; }

    public string TokenHash { get; }

    public RefreshTokenResult(
        string token,
        string tokenHash)
    {
        Token = token;
        TokenHash = tokenHash;
    }
}