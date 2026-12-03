using System.Security.Cryptography;
using System.Text;
using BuildingHub.Modules.Identity.Application.Abstractions;

namespace BuildingHub.Modules.Identity.Infrastructure.Authentication;

public sealed class RefreshTokenGenerator
    : IRefreshTokenGenerator
{
    private const int TokenSizeInBytes = 32;

    public RefreshTokenResult Generate()
    {
        var randomBytes =
            RandomNumberGenerator.GetBytes(
                TokenSizeInBytes);

        var token = Convert
            .ToBase64String(randomBytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        var tokenHash = Hash(token);

        return new RefreshTokenResult(
            token,
            tokenHash);
    }

    public string Hash(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var tokenBytes = Encoding.UTF8.GetBytes(token);

        var hashBytes = SHA256.HashData(tokenBytes);

        return Convert
            .ToHexString(hashBytes)
            .ToLowerInvariant();
    }
}