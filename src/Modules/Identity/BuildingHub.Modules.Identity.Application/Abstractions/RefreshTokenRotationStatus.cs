namespace BuildingHub.Modules.Identity.Application.Abstractions;

public enum RefreshTokenRotationStatus
{
    InvalidToken = 0,

    Success = 1,

    TokenExpired = 2,

    TokenRevoked = 3,

    SessionExpired = 4,

    SessionRevoked = 5,

    ReuseDetected = 6
}