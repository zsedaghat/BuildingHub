using BuildingHub.Modules.Identity.Domain.Entities;

namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed class RefreshTokenRotationDecision
{
    public RefreshTokenRotationStatus Status { get; }

    public RefreshToken? ReplacementToken { get; }

    public bool Succeeded =>
        Status == RefreshTokenRotationStatus.Success;

    private RefreshTokenRotationDecision(
        RefreshTokenRotationStatus status,
        RefreshToken? replacementToken)
    {
        Status = status;
        ReplacementToken = replacementToken;
    }

    public static RefreshTokenRotationDecision Success(
        RefreshToken replacementToken)
    {
        ArgumentNullException.ThrowIfNull(replacementToken);

        return new RefreshTokenRotationDecision(
            RefreshTokenRotationStatus.Success,
            replacementToken);
    }

    public static RefreshTokenRotationDecision Failure(
        RefreshTokenRotationStatus status)
    {
        if (!Enum.IsDefined(status) ||
            status == RefreshTokenRotationStatus.Success)
        {
            throw new ArgumentOutOfRangeException(
                nameof(status),
                "A valid failure status is required.");
        }

        return new RefreshTokenRotationDecision(
            status,
            null);
    }
}