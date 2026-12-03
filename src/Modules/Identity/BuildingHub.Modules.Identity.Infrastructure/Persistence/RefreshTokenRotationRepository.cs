using System.Data;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BuildingHub.Modules.Identity.Infrastructure.Persistence;

public sealed class RefreshTokenRotationRepository
    : IRefreshTokenRotationRepository
{
    private readonly IdentityDbContext _dbContext;

    public RefreshTokenRotationRepository(
        IdentityDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<RefreshTokenRotationStatus> RotateAsync(
        string currentTokenHash,
        Func<
            RefreshTokenRotationContext,
            RefreshTokenRotationDecision> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(
            currentTokenHash);

        ArgumentNullException.ThrowIfNull(operation);

        cancellationToken.ThrowIfCancellationRequested();

        // Rotation requires an independent, clean unit of work.
        if (_dbContext.ChangeTracker.Entries().Any())
        {
            throw new InvalidOperationException(
                "Rotation requires a clean DbContext.");
        }

        await using var transaction =
            await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        try
        {
            // Find the session without tracking the token.
            var sessionId = await _dbContext.RefreshTokens
                .AsNoTracking()
                .Where(x => x.TokenHash == currentTokenHash)
                .Select(x => (Guid?)x.SessionId)
                .SingleOrDefaultAsync(cancellationToken);

            if (sessionId is null)
            {
                await transaction.RollbackAsync(
                    cancellationToken);

                return RefreshTokenRotationStatus.InvalidToken;
            }

            // Lock the session before reading token state.
            var sessions = await _dbContext.UserSessions
                .FromSqlInterpolated($"""
                    SELECT *
                    FROM identity.user_sessions
                    WHERE id = {sessionId.Value}
                    FOR UPDATE
                    """)
                .AsTracking()
                .ToListAsync(cancellationToken);

            var session = sessions.SingleOrDefault();

            if (session is null)
            {
                await transaction.RollbackAsync(
                    cancellationToken);

                return RefreshTokenRotationStatus.InvalidToken;
            }

            // Reload the token after acquiring the session lock.
            var currentToken =
                await _dbContext.RefreshTokens
                    .AsTracking()
                    .SingleOrDefaultAsync(
                        x => x.TokenHash == currentTokenHash &&
                             x.SessionId == session.Id,
                        cancellationToken);

            if (currentToken is null)
            {
                await transaction.RollbackAsync(
                    cancellationToken);

                return RefreshTokenRotationStatus.InvalidToken;
            }

            var context = new RefreshTokenRotationContext(
                session,
                currentToken);

            // Application decides using the latest locked state.
            var decision = operation(context);

            ArgumentNullException.ThrowIfNull(decision);

            if (decision.Succeeded)
            {
                var replacementToken =
                    decision.ReplacementToken!;

                ValidateReplacement(
                    session,
                    currentToken,
                    replacementToken);

                // Step 1: Persist consumption of the old token.
                await _dbContext.SaveChangesAsync(
                    cancellationToken);

                // Step 2: Insert the replacement token.
                _dbContext.RefreshTokens.Add(
                    replacementToken);

                await _dbContext.SaveChangesAsync(
                    cancellationToken);

                // Step 3: Link old token to its replacement.
                currentToken.SetReplacement(
                    replacementToken.Id);

                await _dbContext.SaveChangesAsync(
                    cancellationToken);

                await transaction.CommitAsync(
                    cancellationToken);

                return RefreshTokenRotationStatus.Success;
            }


            if (decision.Status ==
                RefreshTokenRotationStatus.ReuseDetected)
            {
                if (session.RevokedAtUtc is null)
                {
                    throw new InvalidOperationException(
                        "Reuse detection must revoke the session.");
                }

                // Use the exact timestamp at which the session was revoked.
                var revokedAtUtc = session.RevokedAtUtc.Value;

                // Load every refresh token belonging to this session.
                var sessionTokens = await _dbContext.RefreshTokens
                    .Where(x => x.SessionId == session.Id)
                    .ToListAsync(cancellationToken);

                // Revoke all tokens, including consumed tokens.
                foreach (var token in sessionTokens)
                {
                    token.Revoke(revokedAtUtc);
                }

                // Persist session and token revocation atomically.
                await _dbContext.SaveChangesAsync(
                    cancellationToken);

                await transaction.CommitAsync(
                    cancellationToken);

                return RefreshTokenRotationStatus.ReuseDetected;
            }


            // Other failure statuses must not persist changes.
            await transaction.RollbackAsync(
                cancellationToken);

            return decision.Status;
        }
        finally
        {
            // Prevent stale or rolled-back entities from
            // remaining tracked in this DbContext.
            _dbContext.ChangeTracker.Clear();
        }
    }

    private static void ValidateReplacement(
        UserSession session,
        RefreshToken currentToken,
        RefreshToken replacementToken)
    {
        if (currentToken.ConsumedAtUtc is null)
        {
            throw new InvalidOperationException(
                "Current refresh token must be consumed.");
        }

        if (currentToken.RevokedAtUtc is not null ||
            currentToken.ReplacedByTokenId is not null)
        {
            throw new InvalidOperationException(
                "Current refresh token is not in a valid rotation state.");
        }

        if (replacementToken.SessionId != session.Id)
        {
            throw new InvalidOperationException(
                "Replacement token must belong to the same session.");
        }

        if (replacementToken.Id == currentToken.Id)
        {
            throw new InvalidOperationException(
                "Replacement token must have a new ID.");
        }

        if (replacementToken.TokenHash ==
            currentToken.TokenHash)
        {
            throw new InvalidOperationException(
                "Replacement token must have a new hash.");
        }

        if (replacementToken.ConsumedAtUtc is not null ||
            replacementToken.RevokedAtUtc is not null ||
            replacementToken.ReplacedByTokenId is not null)
        {
            throw new InvalidOperationException(
                "Replacement token must be in its initial state.");
        }

        if (replacementToken.CreatedAtUtc !=
            currentToken.ConsumedAtUtc.Value)
        {
            throw new InvalidOperationException(
                "Replacement creation time must match consumption time.");
        }

        if (replacementToken.ExpiresAtUtc >
            session.AbsoluteExpiresAtUtc)
        {
            throw new InvalidOperationException(
                "Replacement expiration cannot exceed session expiration.");
        }

        if (!session.IsActiveAt(
                replacementToken.CreatedAtUtc))
        {
            throw new InvalidOperationException(
                "Cannot rotate a token for an inactive session.");
        }

        if (session.LastSeenAtUtc !=
            replacementToken.CreatedAtUtc)
        {
            throw new InvalidOperationException(
                "Session last seen time must match rotation time.");
        }
    }
}