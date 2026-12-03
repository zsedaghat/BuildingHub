
using System.ComponentModel.DataAnnotations;

namespace BuildingHub.Api.Contracts.Authentication;

public sealed record RefreshTokenRequest(
    [Required]
    [RegularExpression(@"^[A-Za-z0-9_-]{43}$")]
    string RefreshToken)
{
    public override string ToString()
    {
        return nameof(RefreshTokenRequest);
    }
}
