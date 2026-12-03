
using System.Data;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BuildingHub.Modules.Identity.Infrastructure.Persistence;

public sealed class SessionRepository :
    ISessionRepository,
    ISessionRevocationRepository
{
    private readonly IdentityDbContext _dbContext;

    public SessionRepository(IdentityDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    // ==========================================
    // Create Session
    // ==========================================

    public async Task CreateAsync(
        UserSession session,
        RefreshToken refreshToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(refreshToken);

        if (refreshToken.SessionId != session.Id)
        {
            throw new ArgumentException(
                "Refresh token must belong to the specified session.",
                nameof(refreshToken));
        }

        if (refreshToken.CreatedAtUtc != session.CreatedAtUtc)
        {
            throw new ArgumentException(
                "Initial refresh token and session must have the same creation time.",
                nameof(refreshToken));
        }

        if (refreshToken.ExpiresAtUtc > session.AbsoluteExpiresAtUtc)
        {
            throw new ArgumentException(
                "Refresh token expiration cannot exceed session expiration.",
                nameof(refreshToken));
        }

        if (session.RevokedAtUtc is not null ||
            session.LastSeenAtUtc != session.CreatedAtUtc)
        {
            throw new ArgumentException(
                "Session must be in its initial state.",
                nameof(session));
        }

        if (refreshToken.ConsumedAtUtc is not null ||
            refreshToken.RevokedAtUtc is not null ||
            refreshToken.ReplacedByTokenId is not null)
        {
            throw new ArgumentException(
                "Refresh token must be in its initial state.",
                nameof(refreshToken));
        }

        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        try
        {
            // Lock the user row before creating a session.
            // LogoutAll uses the same lock.
            var userExists = await LockUserRowAsync(
                session.UserId,
                cancellationToken);

            if (!userExists)
            {
                throw new InvalidOperationException(
                    "Cannot create a session for a user that does not exist.");
            }

            _dbContext.UserSessions.Add(session);

            _dbContext.RefreshTokens.Add(refreshToken);

            await _dbContext.SaveChangesAsync(
                cancellationToken);

            await transaction.CommitAsync(
                cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(
                cancellationToken);

            throw;
        }
    }

    // ==========================================
    // Get Session
    // ==========================================

    public async Task<UserSession?> GetByIdAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserSessions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == sessionId,
                cancellationToken);
    }

    // ==========================================
    // Revoke Current Session
    // ==========================================

    public async Task<bool> RevokeAsync(
        Guid userId,
        Guid sessionId,
        DateTime nowUtc,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ValidateRevocationArguments(
            userId,
            nowUtc,
            reason);

        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Session ID is required.",
                nameof(sessionId));
        }

        EnsureCleanChangeTracker();

        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        try
        {
            // Lock the session before changing its state.
            var sessions = await _dbContext.UserSessions
                .FromSqlInterpolated($"""
                    SELECT *
                    FROM identity.user_sessions
                    WHERE id = {sessionId}
                    FOR UPDATE
                    """)
                .AsTracking()
                .ToListAsync(cancellationToken);

            var session = sessions.SingleOrDefault();

            if (session is null || session.UserId != userId)
            {
                await transaction.RollbackAsync(
                    cancellationToken);

                return false;
            }

            // Revoke the session.
            // Revoke is idempotent.
            session.Revoke(nowUtc, reason);

            // Revoke every refresh token belonging to this session.
            var refreshTokens = await _dbContext.RefreshTokens
                .Where(x => x.SessionId == sessionId)
                .ToListAsync(cancellationToken);

            foreach (var refreshToken in refreshTokens)
            {
                refreshToken.Revoke(nowUtc);
            }

            await _dbContext.SaveChangesAsync(
                cancellationToken);

            await transaction.CommitAsync(
                cancellationToken);

            return true;
        }
        finally
        {
            _dbContext.ChangeTracker.Clear();
        }
    }

    // ==========================================
    // Revoke All User Sessions
    // ==========================================

    public async Task<int> RevokeAllAsync(
        Guid userId,
        DateTime nowUtc,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ValidateRevocationArguments(
            userId,
            nowUtc,
            reason);

        EnsureCleanChangeTracker();

        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        try
        {
            // Lock the user first.
            // CreateAsync uses the exact same lock.
            var userExists = await LockUserRowAsync(
                userId,
                cancellationToken);

            if (!userExists)
            {
                await transaction.CommitAsync(
                    cancellationToken);

                return 0;
            }

            // Lock all user sessions in a stable order.
            // This helps prevent deadlocks.
            var sessions = await _dbContext.UserSessions
                .FromSqlInterpolated($"""
                    SELECT *
                    FROM identity.user_sessions
                    WHERE user_id = {userId}
                    ORDER BY id
                    FOR UPDATE
                    """)
                .AsTracking()
                .ToListAsync(cancellationToken);

            if (sessions.Count == 0)
            {
                await transaction.CommitAsync(
                    cancellationToken);

                return 0;
            }

            // Count sessions that are newly revoked.
            var newlyRevokedCount = sessions.Count(
                x => x.RevokedAtUtc is null);

            // Revoke all sessions.
            foreach (var session in sessions)
            {
                session.Revoke(nowUtc, reason);
            }

            var sessionIds = sessions
                .Select(x => x.Id)
                .ToArray();

            // Revoke every refresh token belonging
            // to any of the user's sessions.
            var refreshTokens = await _dbContext.RefreshTokens
                .Where(x => sessionIds.Contains(x.SessionId))
                .ToListAsync(cancellationToken);

            foreach (var refreshToken in refreshTokens)
            {
                refreshToken.Revoke(nowUtc);
            }

            await _dbContext.SaveChangesAsync(
                cancellationToken);

            await transaction.CommitAsync(
                cancellationToken);

            return newlyRevokedCount;
        }
        finally
        {
            _dbContext.ChangeTracker.Clear();
        }
    }

    // ==========================================
    // User Row Lock
    // ==========================================

    private async Task<bool> LockUserRowAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        // PostgreSQL SELECT FOR UPDATE.
        // Both CreateAsync and RevokeAllAsync
        // must acquire this lock before changing sessions.

        var users = await _dbContext.Users
            .FromSqlInterpolated($"""
                SELECT *
                FROM identity."AspNetUsers"
                WHERE "Id" = {userId}
                FOR UPDATE
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return users.Count == 1;
    }

    // ==========================================
    // Validation Helpers
    // ==========================================

    private void EnsureCleanChangeTracker()
    {
        if (_dbContext.ChangeTracker.Entries().Any())
        {
            throw new InvalidOperationException(
                "Session revocation requires a clean DbContext.");
        }
    }

    private static void ValidateRevocationArguments(
        Guid userId,
        DateTime nowUtc,
        string reason)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException(
                "User ID is required.",
                nameof(userId));
        }

        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Timestamp must be UTC.",
                nameof(nowUtc));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (reason.Length > 100)
        {
            throw new ArgumentException(
                "Revocation reason cannot exceed 100 characters.",
                nameof(reason));
        }
    }
}
