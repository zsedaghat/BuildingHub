using BuildingHub.Modules.Identity.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace BuildingHub.Modules.Identity.Infrastructure.Authentication;

public sealed class SessionPolicy : ISessionPolicy
{
    public TimeSpan RefreshTokenLifetime { get; }

    public TimeSpan AbsoluteSessionLifetime { get; }

    public SessionPolicy(IOptions<SessionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var sessionOptions = options.Value;

        RefreshTokenLifetime = TimeSpan.FromDays(
            sessionOptions.RefreshTokenExpirationDays);

        AbsoluteSessionLifetime = TimeSpan.FromDays(
            sessionOptions.AbsoluteSessionExpirationDays);
    }
}