using BuildingHub.Modules.Community.Application.Abstractions;

namespace BuildingHub.Modules.Community.Application.Buildings.Settings.Get;

public sealed class GetBuildingSettingsQueryHandler
{
    private readonly IBuildingRepository _repository;

    public GetBuildingSettingsQueryHandler(
        IBuildingRepository repository)
    {
        _repository = repository;
    }

    public async Task<GetBuildingSettingsResponse?> Handle(
        GetBuildingSettingsQuery query,
        CancellationToken cancellationToken = default)
    {
        var building = await _repository.GetByIdWithSettingsAsync(
            query.BuildingId,
            cancellationToken);

        if (building is null)
            return null;

        var settings = building.Settings;

        return new GetBuildingSettingsResponse(
            building.Id,
            settings.MembershipApprovalMode,
            settings.ManagerCanAddUnitMembers,
            settings.HouseholdMemberInvitationPolicy,
            settings.HouseholdInvitationApprovalMode,
            settings.CreatedAtUtc,
            settings.UpdatedAtUtc);
    }
}