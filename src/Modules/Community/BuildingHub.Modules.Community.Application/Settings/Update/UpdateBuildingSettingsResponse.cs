using BuildingHub.Modules.Community.Domain.Enums;

namespace BuildingHub.Modules.Community.Application.Buildings.Settings.Update;

public sealed record UpdateBuildingSettingsResponse(
    Guid BuildingId,
    BuildingMembershipApprovalMode MembershipApprovalMode,
    bool ManagerCanAddUnitMembers,
    HouseholdMemberInvitationPolicy HouseholdMemberInvitationPolicy,
    HouseholdInvitationApprovalMode HouseholdInvitationApprovalMode,
    DateTime UpdatedAtUtc);