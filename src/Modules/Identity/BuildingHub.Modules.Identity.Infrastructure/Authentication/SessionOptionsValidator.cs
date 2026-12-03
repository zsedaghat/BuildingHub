using Microsoft.Extensions.Options;

namespace BuildingHub.Modules.Identity.Infrastructure.Authentication;

public sealed class SessionOptionsValidator
    : IValidateOptions<SessionOptions>
{
    public ValidateOptionsResult Validate(
        string? name,
        SessionOptions options)
    {
        var errors = new List<string>();

        if (options.RefreshTokenExpirationDays
            is < 1 or > 90)
        {
            errors.Add(
                "Session:RefreshTokenExpirationDays must be between 1 and 90.");
        }

        if (options.AbsoluteSessionExpirationDays
            is < 1 or > 365)
        {
            errors.Add(
                "Session:AbsoluteSessionExpirationDays must be between 1 and 365.");
        }

        if (options.RefreshTokenExpirationDays >
            options.AbsoluteSessionExpirationDays)
        {
            errors.Add(
                "Refresh token expiration cannot exceed absolute session expiration.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}