namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface IRefreshTokenRotationService
{
    Task<RefreshTokenRotationResult> RotateAsync(
        string refreshToken,
        CancellationToken cancellationToken = default);
}