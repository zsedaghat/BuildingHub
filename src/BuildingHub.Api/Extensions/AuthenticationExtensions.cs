
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BuildingHub.Api.Extensions;

public static class AuthenticationExtensions
{
    public static IServiceCollection AddBuildingHubAuthentication(
        this IServiceCollection services)
    {
        services
            .AddAuthentication(
                JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services
            .AddOptions<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>(
                (bearerOptions, jwtOptions) =>
                {
                    var jwt = jwtOptions.Value;

                    bearerOptions.MapInboundClaims = false;

                    bearerOptions.IncludeErrorDetails = false;

                    bearerOptions.SaveToken = false;

                    bearerOptions.TokenValidationParameters =
                        new TokenValidationParameters
                        {
                            ValidateIssuer = true,
                            ValidIssuer = jwt.Issuer,

                            ValidateAudience = true,
                            ValidAudience = jwt.Audience,

                            ValidateIssuerSigningKey = true,

                            IssuerSigningKey =
                                new SymmetricSecurityKey(
                                    Convert.FromBase64String(
                                        jwt.SigningKey)),

                            RequireSignedTokens = true,
                            RequireExpirationTime = true,
                            ValidateLifetime = true,

                            ValidAlgorithms = new[]
                            {
                                SecurityAlgorithms.HmacSha256
                            },

                            ClockSkew = TimeSpan.Zero,

                            NameClaimType = "sub"
                        };

                    // Session validation after JWT validation
                    bearerOptions.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = async context =>
                        {
                            var principal = context.Principal;

                            var userIdValue =
                                principal?.FindFirst("sub")?.Value;

                            var sessionIdValue =
                                principal?.FindFirst("sid")?.Value;

                            if (!Guid.TryParse(
                                    userIdValue,
                                    out var userId) ||
                                !Guid.TryParse(
                                    sessionIdValue,
                                    out var sessionId) ||
                                userId == Guid.Empty ||
                                sessionId == Guid.Empty)
                            {
                                context.Fail(
                                    "Required authentication claims are invalid.");

                                return;
                            }

                            var sessionValidator =
                                context.HttpContext.RequestServices
                                    .GetRequiredService<
                                        ISessionValidationService>();

                            var isValid =
                                await sessionValidator.IsValidAsync(
                                    userId,
                                    sessionId,
                                    context.HttpContext.RequestAborted);

                            if (!isValid)
                            {
                                context.Fail(
                                    "The user session is invalid or expired.");
                            }
                        }
                    };
                })
            .ValidateOnStart();

        services.AddAuthorization();

        return services;
    }
}
