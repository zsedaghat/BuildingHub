using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Application.Sessions;
using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BuildingHub.Modules.Identity.Infrastructure.DependencyInjection;

public static class SessionServiceCollectionExtensions
{
    public static IServiceCollection AddSessionInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Session options validation

        services.AddSingleton<
            IValidateOptions<SessionOptions>,
            SessionOptionsValidator>();

        services.AddOptions<SessionOptions>()
            .Bind(configuration.GetSection(
                SessionOptions.SectionName))
            .ValidateOnStart();

        // Session validation

        services.AddScoped<
            ISessionValidationService,
            SessionValidationService>();

        // Refresh token generation

        services.AddSingleton<
            IRefreshTokenGenerator,
            RefreshTokenGenerator>();

        // Session policy

        services.AddSingleton<
            ISessionPolicy,
            SessionPolicy>();

        // Session persistence

        services.AddScoped<SessionRepository>();

        services.AddScoped<ISessionRepository>(
            provider =>
                provider.GetRequiredService<SessionRepository>());

        services.AddScoped<ISessionRevocationRepository>(
            provider =>
                provider.GetRequiredService<SessionRepository>());

        services.AddScoped<
    ISessionRevocationService,
    SessionRevocationService>();

        // Session creation

        services.AddScoped<
            ISessionCreationService,
            SessionCreationService>();

        // Refresh token rotation persistence

        services.AddScoped<
            IRefreshTokenRotationRepository,
            RefreshTokenRotationRepository>();

        // Refresh token rotation service

        services.AddScoped<
            IRefreshTokenRotationService,
            RefreshTokenRotationService>();

        return services;
    }
}