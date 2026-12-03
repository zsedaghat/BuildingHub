using System.ComponentModel.DataAnnotations;

namespace BuildingHub.Api.Contracts.Authentication;

public sealed record VerifyLoginOtpRequest(
    Guid ChallengeId,

    [Required]
    [RegularExpression(@"^[0-9]{6}$")]
    string Code,

    [Range(1, 2)]
    int ClientType,

    [MaxLength(100)]
    string? DeviceName = null)
{
    public override string ToString()
    {
        return nameof(VerifyLoginOtpRequest);
    }
}