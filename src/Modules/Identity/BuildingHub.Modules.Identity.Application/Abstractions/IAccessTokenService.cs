namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface IAccessTokenService
{
    AccessTokenResult Generate(
        Guid userId,
        Guid sessionId,
        DateTime? maximumExpiresAtUtc = null);
}