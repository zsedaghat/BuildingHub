
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildingHub.Modules.Identity.Infrastructure.Persistence.Configurations;

public sealed class RefreshTokenConfiguration
    : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(
        EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens", "identity", table =>
        {
            table.HasCheckConstraint(
                "ck_refresh_tokens_hash",
                "token_hash ~ '^[0-9a-f]{64}$'");

            table.HasCheckConstraint(
                "ck_refresh_tokens_expiration",
                "expires_at_utc > created_at_utc");

            table.HasCheckConstraint(
                "ck_refresh_tokens_consumption",
                "consumed_at_utc IS NULL OR " +
                "(consumed_at_utc >= created_at_utc AND " +
                "consumed_at_utc < expires_at_utc)");

            table.HasCheckConstraint(
                "ck_refresh_tokens_revocation",
                "revoked_at_utc IS NULL OR " +
                "revoked_at_utc >= created_at_utc");

            table.HasCheckConstraint(
    "ck_refresh_tokens_replacement",
    "replaced_by_token_id IS NULL OR " +
    "consumed_at_utc IS NOT NULL");

            table.HasCheckConstraint(
                "ck_refresh_tokens_self_replacement",
                "replaced_by_token_id IS NULL OR " +
                "replaced_by_token_id <> id");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.SessionId)
            .HasColumnName("session_id")
            .IsRequired();

        builder.Property(x => x.TokenHash)
            .HasColumnName("token_hash")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .HasColumnName("created_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.ExpiresAtUtc)
            .HasColumnName("expires_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.ConsumedAtUtc)
            .HasColumnName("consumed_at_utc")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.RevokedAtUtc)
            .HasColumnName("revoked_at_utc")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.ReplacedByTokenId)
            .HasColumnName("replaced_by_token_id");

        builder.HasOne<UserSession>()
            .WithMany()
            .HasForeignKey(x => x.SessionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasAlternateKey(x => new
        {
            x.SessionId,
            x.Id
        });

        builder.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(x => new
            {
                x.SessionId,
                x.ReplacedByTokenId
            })
            .HasPrincipalKey(x => new
            {
                x.SessionId,
                x.Id
            })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.TokenHash)
            .IsUnique()
            .HasDatabaseName("ux_refresh_tokens_hash");

        builder.HasIndex(
                x => x.SessionId,
                "IX_RefreshToken_SessionId")
            .HasDatabaseName("ix_refresh_tokens_session_id");

        builder.HasIndex(
                x => x.SessionId,
                "IX_RefreshToken_Unconsumed")
            .IsUnique()
            .HasDatabaseName("ux_refresh_tokens_unconsumed")
            .HasFilter(
                "consumed_at_utc IS NULL AND " +
                "revoked_at_utc IS NULL");

        builder.HasIndex(x => x.ReplacedByTokenId)
            .IsUnique()
            .HasDatabaseName("ux_refresh_tokens_replacement")
            .HasFilter("replaced_by_token_id IS NOT NULL");

        builder.HasIndex(x => x.ExpiresAtUtc)
            .HasDatabaseName("ix_refresh_tokens_expiration");
    }
}
