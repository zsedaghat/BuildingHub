
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildingHub.Modules.Identity.Infrastructure.Persistence.Configurations;

public sealed class UserSessionConfiguration
    : IEntityTypeConfiguration<UserSession>
{
    public void Configure(
        EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions", "identity", table =>
        {
            table.HasCheckConstraint(
                "ck_user_sessions_client_type",
                "client_type IN (1, 2)");

            table.HasCheckConstraint(
                "ck_user_sessions_expiration",
                "absolute_expires_at_utc > created_at_utc");

            table.HasCheckConstraint(
                "ck_user_sessions_last_seen",
                "last_seen_at_utc >= created_at_utc");

            table.HasCheckConstraint(
                "ck_user_sessions_revocation",
                "revoked_at_utc IS NULL OR " +
                "revoked_at_utc >= created_at_utc");

            table.HasCheckConstraint(
                "ck_user_sessions_revocation_reason",
                "revocation_reason IS NULL OR " +
                "revoked_at_utc IS NOT NULL");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.UserId)
            .HasColumnName("user_id")
            .IsRequired();

        builder.Property(x => x.ClientType)
            .HasColumnName("client_type")
            .HasConversion<int>()
            .IsRequired();

        builder.Property(x => x.DeviceName)
            .HasColumnName("device_name")
            .HasMaxLength(100);

        builder.Property(x => x.CreatedAtUtc)
            .HasColumnName("created_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.LastSeenAtUtc)
            .HasColumnName("last_seen_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.AbsoluteExpiresAtUtc)
            .HasColumnName("absolute_expires_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.RevokedAtUtc)
            .HasColumnName("revoked_at_utc")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.RevocationReason)
            .HasColumnName("revocation_reason")
            .HasMaxLength(100);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(
        x => x.UserId,
        "IX_UserSession_UserId")
    .HasDatabaseName("ix_user_sessions_user_id");

        builder.HasIndex(
                x => x.UserId,
                "IX_UserSession_NotRevoked")
            .HasDatabaseName("ix_user_sessions_not_revoked")
            .HasFilter("revoked_at_utc IS NULL");

        builder.HasIndex(x => x.AbsoluteExpiresAtUtc)
            .HasDatabaseName("ix_user_sessions_expiration");
    }
}
