using BuildingHub.Modules.Community.Application.Abstractions;

namespace BuildingHub.Modules.Community.Application.Buildings.Settings.Update;

public sealed class UpdateBuildingSettingsCommandHandler
{
    private readonly IBuildingRepository _repository;

    public UpdateBuildingSettingsCommandHandler(
        IBuildingRepository repository)
    {
        _repository = repository;
    }

    public async Task<UpdateBuildingSettingsResponse?> Handle(
        UpdateBuildingSettingsCommand command,
        CancellationToken cancellationToken = default)
    {
        var building = await _repository.GetByIdWithSettingsAsync(
            command.BuildingId,
            cancellationToken);

        if (building is null)
            return null;

        building.UpdateSettings(
            command.MembershipApprovalMode,
            command.ManagerCanAddUnitMembers,
            command.HouseholdMemberInvitationPolicy,
            command.HouseholdInvitationApprovalMode);

        await _repository.UpdateAsync(
            building,
            cancellationToken);

        var settings = building.Settings;

        return new UpdateBuildingSettingsResponse(
            building.Id,
            settings.MembershipApprovalMode,
            settings.ManagerCanAddUnitMembers,
            settings.HouseholdMemberInvitationPolicy,
            settings.HouseholdInvitationApprovalMode,
            settings.UpdatedAtUtc);
    }
}