namespace BuildingHub.Modules.Identity.Application.Abstractions;

public interface IRefreshTokenGenerator
{
    RefreshTokenResult Generate();

    string Hash(string token);
}