using BuildingHub.Modules.Identity.Domain.Entities;

namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed class RefreshTokenRotationContext
{
    public UserSession Session { get; }

    public RefreshToken CurrentToken { get; }

    public RefreshTokenRotationContext(
        UserSession session,
        RefreshToken currentToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(currentToken);

        if (currentToken.SessionId != session.Id)
        {
            throw new ArgumentException(
                "Refresh token must belong to the specified session.",
                nameof(currentToken));
        }

        Session = session;
        CurrentToken = currentToken;
    }
}