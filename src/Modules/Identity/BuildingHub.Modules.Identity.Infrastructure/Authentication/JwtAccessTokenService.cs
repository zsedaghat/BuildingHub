using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using BuildingHub.Modules.Identity.Application.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BuildingHub.Modules.Identity.Infrastructure.Authentication;

public sealed class JwtAccessTokenService : IAccessTokenService
{
    private readonly JwtOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly SigningCredentials _signingCredentials;

    public JwtAccessTokenService(
        IOptions<JwtOptions> options,
        TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;

        var keyBytes = Convert.FromBase64String(
            _options.SigningKey);

        var securityKey = new SymmetricSecurityKey(keyBytes);

        _signingCredentials = new SigningCredentials(
            securityKey,
            SecurityAlgorithms.HmacSha256);
    }

    public AccessTokenResult Generate(
        Guid userId,
        Guid sessionId,
        DateTime? maximumExpiresAtUtc = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException(
                "User ID is required.",
                nameof(userId));
        }

        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Session ID is required.",
                nameof(sessionId));
        }

        if (maximumExpiresAtUtc.HasValue &&
            maximumExpiresAtUtc.Value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Maximum expiration must be UTC.",
                nameof(maximumExpiresAtUtc));
        }

        var now = _timeProvider.GetUtcNow();

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(
            now.ToUnixTimeSeconds());

        var expiresAt = issuedAt.AddMinutes(
            _options.AccessTokenExpirationMinutes);

        if (maximumExpiresAtUtc.HasValue)
        {
            var maximumExpiration =
                new DateTimeOffset(
                    maximumExpiresAtUtc.Value);

            var normalizedMaximumExpiration =
                DateTimeOffset.FromUnixTimeSeconds(
                    maximumExpiration.ToUnixTimeSeconds());

            if (normalizedMaximumExpiration < expiresAt)
            {
                expiresAt = normalizedMaximumExpiration;
            }
        }

        if (expiresAt <= now)
        {
            throw new AccessTokenLifetimeExceededException();
        }

        var claims = new[]
        {
            new Claim(
                JwtRegisteredClaimNames.Sub,
                userId.ToString()),

            new Claim(
                JwtRegisteredClaimNames.Jti,
                Guid.NewGuid().ToString()),

            new Claim(
                "sid",
                sessionId.ToString()),

            new Claim(
                JwtRegisteredClaimNames.Iat,
                issuedAt.ToUnixTimeSeconds()
                    .ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };

        var jwt = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: issuedAt.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: _signingCredentials);

        var token = new JwtSecurityTokenHandler()
            .WriteToken(jwt);

        return new AccessTokenResult(
            token,
            expiresAt.UtcDateTime);
    }
}