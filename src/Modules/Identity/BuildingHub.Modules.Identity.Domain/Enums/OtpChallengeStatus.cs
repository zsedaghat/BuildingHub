namespace BuildingHub.Modules.Identity.Domain.Enums;

public enum OtpChallengeStatus
{
    Active = 1,
    Consumed = 2,
    Superseded = 3,
    Expired = 4,
    Locked = 5
}