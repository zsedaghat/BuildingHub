namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface ISessionPolicy
{
    TimeSpan RefreshTokenLifetime { get; }

    TimeSpan AbsoluteSessionLifetime { get; }
}