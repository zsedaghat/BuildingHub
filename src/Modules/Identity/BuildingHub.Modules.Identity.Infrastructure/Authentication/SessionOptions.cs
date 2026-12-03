namespace BuildingHub.Modules.Identity.Infrastructure.Authentication;

public sealed class SessionOptions
{
    public const string SectionName = "Session";

    public int RefreshTokenExpirationDays { get; init; } = 30;

    public int AbsoluteSessionExpirationDays { get; init; } = 90;
}