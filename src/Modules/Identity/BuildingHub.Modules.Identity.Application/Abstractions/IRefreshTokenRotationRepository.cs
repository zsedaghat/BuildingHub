namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface IRefreshTokenRotationRepository
{
    Task<RefreshTokenRotationStatus> RotateAsync(
        string currentTokenHash,
        Func<
            RefreshTokenRotationContext,
            RefreshTokenRotationDecision> operation,
        CancellationToken cancellationToken = default);
}