using System.ComponentModel.DataAnnotations;

namespace BuildingHub.Api.Contracts.Authentication;

public sealed record RequestLoginOtpRequest(
    [Required]
    [RegularExpression(@"^\+[1-9][0-9]{7,14}$")]
    string PhoneE164)
{
    public override string ToString()
    {
        return nameof(RequestLoginOtpRequest);
    }
}