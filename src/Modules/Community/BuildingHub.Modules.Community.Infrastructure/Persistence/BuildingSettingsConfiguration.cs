
using BuildingHub.Modules.Community.Domain.Entities;
using BuildingHub.Modules.Community.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildingHub.Modules.Community.Infrastructure.Persistence;

public sealed class BuildingSettingsConfiguration
    : IEntityTypeConfiguration<BuildingSettings>
{
    public void Configure(
        EntityTypeBuilder<BuildingSettings> builder)
    {
        builder.ToTable("building_settings");

        // BuildingId is both PK and FK
        builder.HasKey(x => x.BuildingId);

        builder.Property(x => x.BuildingId)
            .HasColumnName("building_id")
            .ValueGeneratedNever();

        builder.Property(x => x.MembershipApprovalMode)
            .HasColumnName("membership_approval_mode")
            .HasConversion<int>()
            .HasDefaultValue(
                BuildingMembershipApprovalMode.ManagerFinalApproval)
            .IsRequired();

        builder.Property(x => x.ManagerCanAddUnitMembers)
            .HasColumnName("manager_can_add_unit_members")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(x => x.HouseholdMemberInvitationPolicy)
            .HasColumnName("household_member_invitation_policy")
            .HasConversion<int>()
            .HasDefaultValue(
                HouseholdMemberInvitationPolicy.Disabled)
            .IsRequired();

        builder.Property(x => x.HouseholdInvitationApprovalMode)
            .HasColumnName("household_invitation_approval_mode")
            .HasConversion<int>()
            .HasDefaultValue(
                HouseholdInvitationApprovalMode.ManagerApproval)
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .HasColumnName("created_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.UpdatedAtUtc)
            .HasColumnName("updated_at_utc")
            .HasColumnType("timestamp with time zone")
            .IsRequired();
    }
}
