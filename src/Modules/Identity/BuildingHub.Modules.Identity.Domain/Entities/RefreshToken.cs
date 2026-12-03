
namespace BuildingHub.Modules.Identity.Domain.Entities;

public sealed class RefreshToken
{
    private RefreshToken()
    {
    }

    public Guid Id { get; private set; }

    public Guid SessionId { get; private set; }

    public string TokenHash { get; private set; } = null!;

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public DateTime? ConsumedAtUtc { get; private set; }

    public DateTime? RevokedAtUtc { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    // Determines whether this token can currently be used.
    public bool IsActiveAt(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);

        return CreatedAtUtc <= nowUtc &&
               ConsumedAtUtc is null &&
               RevokedAtUtc is null &&
               ExpiresAtUtc > nowUtc;
    }

    // Creates a new refresh token record.
    public static RefreshToken Create(
        Guid id,
        Guid sessionId,
        string tokenHash,
        DateTime nowUtc,
        DateTime expiresAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException(
                "Refresh token ID is required.",
                nameof(id));

        if (sessionId == Guid.Empty)
            throw new ArgumentException(
                "Session ID is required.",
                nameof(sessionId));

        if (string.IsNullOrWhiteSpace(tokenHash) ||
            tokenHash.Length != 64 ||
            !tokenHash.All(Uri.IsHexDigit))
        {
            throw new ArgumentException(
                "A valid SHA-256 hash is required.",
                nameof(tokenHash));
        }

        EnsureUtc(nowUtc);
        EnsureUtc(expiresAtUtc);

        if (expiresAtUtc <= nowUtc)
            throw new ArgumentException(
                "Refresh token expiration must be in the future.",
                nameof(expiresAtUtc));

        return new RefreshToken
        {
            Id = id,
            SessionId = sessionId,
            TokenHash = tokenHash.ToLowerInvariant(),
            CreatedAtUtc = nowUtc,
            ExpiresAtUtc = expiresAtUtc
        };
    }

    // Marks this token as consumed during rotation.
    public void Consume(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);

        if (!IsActiveAt(nowUtc))
            throw new InvalidOperationException(
                "Refresh token is not active.");

        ConsumedAtUtc = nowUtc;
    }

    // Links this consumed token to its replacement.
    public void SetReplacement(Guid replacementTokenId)
    {
        if (ConsumedAtUtc is null)
            throw new InvalidOperationException(
                "Token must be consumed before replacement.");

        if (replacementTokenId == Guid.Empty ||
            replacementTokenId == Id)
        {
            throw new ArgumentException(
                "Invalid replacement token ID.",
                nameof(replacementTokenId));
        }

        if (ReplacedByTokenId is not null)
            throw new InvalidOperationException(
                "Replacement has already been assigned.");

        ReplacedByTokenId = replacementTokenId;
    }

    public void Revoke(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);

        if (RevokedAtUtc is not null)
            return;

        if (nowUtc < CreatedAtUtc)
            throw new ArgumentException(
                "Revocation time cannot be before token creation.",
                nameof(nowUtc));

        RevokedAtUtc = nowUtc;
    }

    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
            throw new ArgumentException(
                "Timestamp must be UTC.");
    }
}
