namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed class AccessTokenLifetimeExceededException
    : InvalidOperationException
{
    public AccessTokenLifetimeExceededException()
        : base("Access token expiration must be in the future.")
    {
    }
}