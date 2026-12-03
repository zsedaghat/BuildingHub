using BuildingHub.Modules.Community.Domain.Enums;

namespace BuildingHub.Modules.Community.Application.Buildings.Settings.Get;

public sealed record GetBuildingSettingsResponse(
    Guid BuildingId,
    BuildingMembershipApprovalMode MembershipApprovalMode,
    bool ManagerCanAddUnitMembers,
    HouseholdMemberInvitationPolicy HouseholdMemberInvitationPolicy,
    HouseholdInvitationApprovalMode HouseholdInvitationApprovalMode,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);