
namespace BuildingHub.Modules.Identity.Application.Abstractions;

public sealed record AccessTokenResult(
    string Token,
    DateTime ExpiresAtUtc);
