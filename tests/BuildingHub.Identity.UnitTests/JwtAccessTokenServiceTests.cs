using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class JwtAccessTokenServiceTests
{
    private static JwtOptions CreateOptions()
    {
        return new JwtOptions
        {
            Issuer = "BuildingHub.Identity.Tests",
            Audience = "BuildingHub.Api.Tests",
            SigningKey = Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(32)),
            AccessTokenExpirationMinutes = 15
        };
    }

    private static JwtAccessTokenService CreateSut(
        JwtOptions options,
        DateTimeOffset? utcNow = null)
    {
        return new JwtAccessTokenService(
            Options.Create(options),
            new FixedTimeProvider(
                utcNow ?? DateTimeOffset.UtcNow));
    }

    private static TokenValidationParameters
        CreateValidationParameters(JwtOptions options)
    {
        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = options.Issuer,

            ValidateAudience = true,
            ValidAudience = options.Audience,

            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Convert.FromBase64String(options.SigningKey)),

            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,

            ValidAlgorithms = new[]
            {
                SecurityAlgorithms.HmacSha256
            },

            ClockSkew = TimeSpan.Zero
        };
    }

    [Fact]
    public void Generate_Should_Return_Valid_Token()
    {
        var options = CreateOptions();
        var service = CreateSut(options);

        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        var result = service.Generate(userId, sessionId);

        var handler = new JwtSecurityTokenHandler
        {
            MapInboundClaims = false
        };

        var principal = handler.ValidateToken(
            result.Token,
            CreateValidationParameters(options),
            out var validatedToken);

        Assert.NotNull(validatedToken);

        Assert.Equal(
            userId.ToString(),
            principal.FindFirst("sub")?.Value);

        Assert.Equal(
            sessionId.ToString(),
            principal.FindFirst("sid")?.Value);

        Assert.NotNull(principal.FindFirst("jti"));

        var jwt = Assert.IsType<JwtSecurityToken>(
            validatedToken);

        Assert.Equal(options.Issuer, jwt.Issuer);
        Assert.Contains(options.Audience, jwt.Audiences);

        Assert.Equal(
            SecurityAlgorithms.HmacSha256,
            jwt.Header.Alg);
    }

    [Fact]
    public void Generate_Should_Return_Correct_Expiration()
    {
        var options = CreateOptions();

        var now = new DateTimeOffset(
            2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var service = CreateSut(options, now);

        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid());

        var expectedExpiration = now
            .AddMinutes(15)
            .UtcDateTime;

        Assert.Equal(
            expectedExpiration,
            result.ExpiresAtUtc);

        var jwt = new JwtSecurityTokenHandler()
            .ReadJwtToken(result.Token);

        Assert.Equal(
            expectedExpiration,
            jwt.ValidTo);

        Assert.Equal(
            now.UtcDateTime,
            jwt.ValidFrom);
    }

    [Fact]
    public void Generate_Should_Create_Unique_Jti()
    {
        var options = CreateOptions();
        var service = CreateSut(options);

        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        var first = service.Generate(userId, sessionId);
        var second = service.Generate(userId, sessionId);

        var handler = new JwtSecurityTokenHandler();

        var firstJwt = handler.ReadJwtToken(first.Token);
        var secondJwt = handler.ReadJwtToken(second.Token);

        Assert.False(string.IsNullOrWhiteSpace(firstJwt.Id));
        Assert.False(string.IsNullOrWhiteSpace(secondJwt.Id));

        Assert.NotEqual(firstJwt.Id, secondJwt.Id);
        Assert.NotEqual(first.Token, second.Token);
    }

    [Fact]
    public void Generate_Should_Reject_Empty_UserId()
    {
        var service = CreateSut(CreateOptions());

        Assert.Throws<ArgumentException>(() =>
            service.Generate(
                Guid.Empty,
                Guid.NewGuid()));
    }

    [Fact]
    public void Generate_Should_Reject_Empty_SessionId()
    {
        var service = CreateSut(CreateOptions());

        Assert.Throws<ArgumentException>(() =>
            service.Generate(
                Guid.NewGuid(),
                Guid.Empty));
    }

    [Fact]
    public void Expired_Token_Should_Be_Rejected()
    {
        var options = CreateOptions();

        var service = CreateSut(
            options,
            DateTimeOffset.UtcNow.AddHours(-1));

        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid());

        var handler = new JwtSecurityTokenHandler();

        Assert.Throws<SecurityTokenExpiredException>(() =>
            handler.ValidateToken(
                result.Token,
                CreateValidationParameters(options),
                out _));
    }

    [Fact]
    public void Tampered_Token_Should_Be_Rejected()
    {
        var options = CreateOptions();
        var service = CreateSut(options);

        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid());

        var parts = result.Token.Split('.');

        var payload = JsonSerializer.Deserialize<
            Dictionary<string, JsonElement>>(
                Base64UrlEncoder.DecodeBytes(parts[1]))!;

        payload["sub"] = JsonSerializer.SerializeToElement(
            Guid.NewGuid().ToString());

        parts[1] = Base64UrlEncoder.Encode(
            JsonSerializer.SerializeToUtf8Bytes(payload));

        var tamperedToken = string.Join(".", parts);

        var handler = new JwtSecurityTokenHandler();

        Assert.ThrowsAny<SecurityTokenException>(() =>
            handler.ValidateToken(
                tamperedToken,
                CreateValidationParameters(options),
                out _));
    }

    [Fact]
    public void Token_With_Wrong_Key_Should_Be_Rejected()
    {
        var options = CreateOptions();
        var service = CreateSut(options);

        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid());

        var parameters = CreateValidationParameters(options);

        parameters.IssuerSigningKey =
            new SymmetricSecurityKey(
                RandomNumberGenerator.GetBytes(32));

        var handler = new JwtSecurityTokenHandler();

        Assert.ThrowsAny<SecurityTokenException>(() =>
            handler.ValidateToken(
                result.Token,
                parameters,
                out _));
    }

    [Fact]
    public void Token_With_Wrong_Issuer_Should_Be_Rejected()
    {
        var options = CreateOptions();
        var service = CreateSut(options);

        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid());

        var parameters = CreateValidationParameters(options);

        parameters.ValidIssuer = "Invalid.Issuer";

        var handler = new JwtSecurityTokenHandler();

        Assert.Throws<SecurityTokenInvalidIssuerException>(() =>
            handler.ValidateToken(
                result.Token,
                parameters,
                out _));
    }

    [Fact]
    public void Token_With_Wrong_Audience_Should_Be_Rejected()
    {
        var options = CreateOptions();
        var service = CreateSut(options);

        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid());

        var parameters = CreateValidationParameters(options);

        parameters.ValidAudience = "Invalid.Audience";

        var handler = new JwtSecurityTokenHandler();

        Assert.Throws<SecurityTokenInvalidAudienceException>(() =>
            handler.ValidateToken(
                result.Token,
                parameters,
                out _));
    }

    // Maximum expiration tests

    [Theory]
    [InlineData(5, 5)]
    [InlineData(15, 15)]
    [InlineData(30, 15)]
    public void Generate_Should_Respect_Maximum_Expiration(
        int maximumLifetimeMinutes,
        int expectedLifetimeMinutes)
    {
        // Arrange
        var options = CreateOptions();

        var now = new DateTimeOffset(
            2026, 11, 28, 10, 0, 0,
            TimeSpan.Zero);

        var service = CreateSut(options, now);

        var maximumExpiresAtUtc = now
            .AddMinutes(maximumLifetimeMinutes)
            .UtcDateTime;

        var expectedExpiration = now
            .AddMinutes(expectedLifetimeMinutes)
            .UtcDateTime;

        // Act
        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid(),
            maximumExpiresAtUtc);

        // Assert
        Assert.Equal(
            expectedExpiration,
            result.ExpiresAtUtc);

        Assert.True(
            result.ExpiresAtUtc <= maximumExpiresAtUtc);

        Assert.Equal(
            DateTimeKind.Utc,
            result.ExpiresAtUtc.Kind);

        var jwt = new JwtSecurityTokenHandler()
            .ReadJwtToken(result.Token);

        Assert.Equal(
            expectedExpiration,
            jwt.ValidTo);

        Assert.Equal(
            now.UtcDateTime,
            jwt.ValidFrom);
    }

    [Fact]
    public void Generate_Should_Normalize_Maximum_Expiration_To_Seconds()
    {
        // Arrange
        var options = CreateOptions();

        var now = new DateTimeOffset(
            2026, 11, 28, 10, 0, 0,
            TimeSpan.Zero)
            .AddMilliseconds(250);

        var service = CreateSut(options, now);

        var maximumExpiresAtUtc = now
            .AddMinutes(5)
            .AddMilliseconds(500)
            .UtcDateTime;

        var expectedExpiration = new DateTime(
            2026, 11, 28, 10, 5, 0,
            DateTimeKind.Utc);

        // Act
        var result = service.Generate(
            Guid.NewGuid(),
            Guid.NewGuid(),
            maximumExpiresAtUtc);

        // Assert
        Assert.Equal(
            expectedExpiration,
            result.ExpiresAtUtc);

        Assert.True(
            result.ExpiresAtUtc <= maximumExpiresAtUtc);

        var jwt = new JwtSecurityTokenHandler()
            .ReadJwtToken(result.Token);

        Assert.Equal(
            expectedExpiration,
            jwt.ValidTo);
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(0)]
    [InlineData(500)]
    public void Generate_Should_Reject_Maximum_Expiration_Without_Usable_Lifetime(
      int offsetMilliseconds)
    {
        // Arrange
        var options = CreateOptions();

        var now = new DateTimeOffset(
            2026, 11, 28, 10, 0, 0,
            TimeSpan.Zero);

        var service = CreateSut(options, now);

        var maximumExpiresAtUtc = now
            .AddMilliseconds(offsetMilliseconds)
            .UtcDateTime;

        // Act & Assert
        Assert.Throws<AccessTokenLifetimeExceededException>(() =>
            service.Generate(
                Guid.NewGuid(),
                Guid.NewGuid(),
                maximumExpiresAtUtc));
    }
    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Generate_Should_Reject_NonUtc_Maximum_Expiration(
        DateTimeKind dateTimeKind)
    {
        // Arrange
        var options = CreateOptions();

        var now = new DateTimeOffset(
            2026, 11, 28, 10, 0, 0,
            TimeSpan.Zero);

        var service = CreateSut(options, now);

        var maximumExpiration = DateTime.SpecifyKind(
            now.AddMinutes(5).UtcDateTime,
            dateTimeKind);

        // Act
        var exception = Assert.Throws<ArgumentException>(() =>
            service.Generate(
                Guid.NewGuid(),
                Guid.NewGuid(),
                maximumExpiration));

        // Assert
        Assert.Equal(
            "maximumExpiresAtUtc",
            exception.ParamName);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }
    }
}