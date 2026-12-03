namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed class RefreshTokenRotationResult
{
    public RefreshTokenRotationStatus Status { get; }

    public bool Succeeded =>
        Status == RefreshTokenRotationStatus.Success;

    public SessionCreationResult? Tokens { get; }

    private RefreshTokenRotationResult(
        RefreshTokenRotationStatus status,
        SessionCreationResult? tokens)
    {
        Status = status;
        Tokens = tokens;
    }

    public static RefreshTokenRotationResult Success(
        SessionCreationResult tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        return new RefreshTokenRotationResult(
            RefreshTokenRotationStatus.Success,
            tokens);
    }

    public static RefreshTokenRotationResult Failure(
        RefreshTokenRotationStatus status)
    {
        if (!Enum.IsDefined(status) ||
            status == RefreshTokenRotationStatus.Success)
        {
            throw new ArgumentOutOfRangeException(
                nameof(status),
                "A valid failure status is required.");
        }

        return new RefreshTokenRotationResult(
            status,
            null);
    }
}