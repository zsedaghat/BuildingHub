
using Microsoft.Extensions.Options;

namespace BuildingHub.Modules.Identity.Infrastructure.Authentication;

public sealed class JwtOptionsValidator
    : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(
        string? name,
        JwtOptions options)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            errors.Add("Jwt:Issuer is required.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            errors.Add("Jwt:Audience is required.");
        }

        if (options.AccessTokenExpirationMinutes < 1 ||
            options.AccessTokenExpirationMinutes > 60)
        {
            errors.Add(
                "Jwt:AccessTokenExpirationMinutes must be between 1 and 60.");
        }

        if (string.IsNullOrWhiteSpace(options.SigningKey))
        {
            errors.Add("Jwt:SigningKey is required.");
        }
        else
        {
            try
            {
                var keyBytes = Convert.FromBase64String(
                    options.SigningKey);

                if (keyBytes.Length < 32)
                {
                    errors.Add(
                        "Jwt:SigningKey must contain at least 32 bytes.");
                }
            }
            catch (FormatException)
            {
                errors.Add(
                    "Jwt:SigningKey must be a valid Base64 string.");
            }
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
