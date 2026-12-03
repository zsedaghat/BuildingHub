
using BuildingHub.Modules.Identity.Domain.Entities;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using BuildingHub.Modules.Identity.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BuildingHub.Modules.Identity.Infrastructure.Persistence;

public sealed class IdentityDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public IdentityDbContext(
        DbContextOptions<IdentityDbContext> options)
        : base(options)
    {
    }

    public DbSet<PhoneOtpChallenge> PhoneOtpChallenges =>
        Set<PhoneOtpChallenge>();

    public DbSet<UserSession> UserSessions =>
        Set<UserSession>();

    public DbSet<RefreshToken> RefreshTokens =>
        Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.HasDefaultSchema("identity");

        // Enforce one account per mobile number.
        builder.Entity<ApplicationUser>()
            .HasIndex(x => x.PhoneNumber)
            .IsUnique()
            .HasFilter("\"PhoneNumber\" IS NOT NULL")
            .HasDatabaseName("ux_identity_users_phone_number");

        builder.ApplyConfiguration(
            new PhoneOtpChallengeConfiguration());

        builder.ApplyConfiguration(
            new UserSessionConfiguration());

        builder.ApplyConfiguration(
            new RefreshTokenConfiguration());
    }
}
