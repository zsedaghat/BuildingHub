
using BuildingHub.Modules.Identity.Domain.Enums;

namespace BuildingHub.Modules.Identity.Domain.Entities;

public sealed class UserSession
{
    private UserSession()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public SessionClientType ClientType { get; private set; }

    public string? DeviceName { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime LastSeenAtUtc { get; private set; }

    public DateTime AbsoluteExpiresAtUtc { get; private set; }

    public DateTime? RevokedAtUtc { get; private set; }

    public string? RevocationReason { get; private set; }

    public bool IsActiveAt(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);

        return CreatedAtUtc <= nowUtc &&
               RevokedAtUtc is null &&
               AbsoluteExpiresAtUtc > nowUtc;
    }

    public static UserSession Create(
        Guid id,
        Guid userId,
        SessionClientType clientType,
        string? deviceName,
        DateTime nowUtc,
        DateTime absoluteExpiresAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException(
                "Session ID is required.",
                nameof(id));

        if (userId == Guid.Empty)
            throw new ArgumentException(
                "User ID is required.",
                nameof(userId));

        if (!Enum.IsDefined(clientType))
            throw new ArgumentOutOfRangeException(
                nameof(clientType));

        EnsureUtc(nowUtc);
        EnsureUtc(absoluteExpiresAtUtc);

        if (absoluteExpiresAtUtc <= nowUtc)
            throw new ArgumentException(
                "Session expiration must be in the future.",
                nameof(absoluteExpiresAtUtc));

        if (deviceName?.Length > 100)
            throw new ArgumentException(
                "Device name cannot exceed 100 characters.",
                nameof(deviceName));

        return new UserSession
        {
            Id = id,
            UserId = userId,
            ClientType = clientType,
            DeviceName = deviceName,
            CreatedAtUtc = nowUtc,
            LastSeenAtUtc = nowUtc,
            AbsoluteExpiresAtUtc = absoluteExpiresAtUtc
        };
    }

    public void UpdateLastSeenAt(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);

        if (!IsActiveAt(nowUtc))
            throw new InvalidOperationException(
                "Cannot update an inactive session.");

        if (nowUtc < LastSeenAtUtc)
            throw new InvalidOperationException(
                "Last seen time cannot move backwards.");

        LastSeenAtUtc = nowUtc;
    }

    public void Revoke(
        DateTime nowUtc,
        string? reason = null)
    {
        EnsureUtc(nowUtc);

        if (RevokedAtUtc is not null)
            return;

        if (nowUtc < CreatedAtUtc)
            throw new ArgumentException(
                "Revocation time cannot be before session creation.",
                nameof(nowUtc));

        if (reason?.Length > 100)
            throw new ArgumentException(
                "Revocation reason cannot exceed 100 characters.",
                nameof(reason));

        RevokedAtUtc = nowUtc;
        RevocationReason = reason;
    }

    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
            throw new ArgumentException(
                "Timestamp must be UTC.");
    }
}
