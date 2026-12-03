
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace BuildingHub.Modules.Identity.Infrastructure.DependencyInjection;

public static class JwtServiceCollectionExtensions
{
    public static IServiceCollection AddJwtInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<
            IValidateOptions<JwtOptions>,
            JwtOptionsValidator>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(
                JwtOptions.SectionName))
            .ValidateOnStart();

        services.TryAddSingleton<TimeProvider>(
            TimeProvider.System);

        services.AddSingleton<
            IAccessTokenService,
            JwtAccessTokenService>();

        return services;
    }
}
