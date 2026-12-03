
using BuildingHub.Modules.Community.Domain.Enums;

namespace BuildingHub.Modules.Community.Domain.Entities;

public class BuildingSettings
{
    public Guid BuildingId { get; private set; }

    public BuildingMembershipApprovalMode MembershipApprovalMode
    { get; private set; }

    public bool ManagerCanAddUnitMembers
    { get; private set; }

    public HouseholdMemberInvitationPolicy HouseholdMemberInvitationPolicy
    { get; private set; }

    public HouseholdInvitationApprovalMode HouseholdInvitationApprovalMode
    { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime UpdatedAtUtc { get; private set; }

    private BuildingSettings()
    {
    }

    private BuildingSettings(Guid buildingId)
    {
        BuildingId = buildingId;

        MembershipApprovalMode =
            BuildingMembershipApprovalMode.ManagerFinalApproval;

        ManagerCanAddUnitMembers = true;

        HouseholdMemberInvitationPolicy =
            HouseholdMemberInvitationPolicy.Disabled;

        HouseholdInvitationApprovalMode =
            HouseholdInvitationApprovalMode.ManagerApproval;

        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = CreatedAtUtc;
    }

    internal static BuildingSettings Create(Guid buildingId)
    {
        if (buildingId == Guid.Empty)
            throw new ArgumentException("BuildingId is required.");

        return new BuildingSettings(buildingId);
    }

    internal void Update(
        BuildingMembershipApprovalMode membershipApprovalMode,
        bool managerCanAddUnitMembers,
        HouseholdMemberInvitationPolicy householdMemberInvitationPolicy,
        HouseholdInvitationApprovalMode householdInvitationApprovalMode)
    {
        if (!Enum.IsDefined(membershipApprovalMode))
            throw new ArgumentOutOfRangeException(nameof(membershipApprovalMode));

        if (!Enum.IsDefined(householdMemberInvitationPolicy))
            throw new ArgumentOutOfRangeException(nameof(householdMemberInvitationPolicy));

        if (!Enum.IsDefined(householdInvitationApprovalMode))
            throw new ArgumentOutOfRangeException(nameof(householdInvitationApprovalMode));

        MembershipApprovalMode = membershipApprovalMode;
        ManagerCanAddUnitMembers = managerCanAddUnitMembers;
        HouseholdMemberInvitationPolicy = householdMemberInvitationPolicy;
        HouseholdInvitationApprovalMode = householdInvitationApprovalMode;

        UpdatedAtUtc = DateTime.UtcNow;
    }
}
