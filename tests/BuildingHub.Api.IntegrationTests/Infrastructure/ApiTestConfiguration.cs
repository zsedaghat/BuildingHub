using System.Security.Cryptography;
using Npgsql;

namespace BuildingHub.Api.IntegrationTests.Infrastructure;

public sealed class ApiTestConfiguration
{
    public const string DatabaseName = "BuildingHub_Test";

    public string ConnectionString { get; }

    public string JwtIssuer { get; } =
        "BuildingHub.Identity.ApiTests";

    public string JwtAudience { get; } =
        "BuildingHub.Api.Tests";

    public string JwtSigningKey { get; }

    public string OtpPepper { get; }

    public ApiTestConfiguration()
    {
        var connectionString =
            Environment.GetEnvironmentVariable(
                "BUILDINGHUB_TEST_CONNECTION");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "BUILDINGHUB_TEST_CONNECTION is not configured.");
        }

        var builder =
            new NpgsqlConnectionStringBuilder(
                connectionString);

        if (!string.Equals(
                builder.Database,
                DatabaseName,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "API integration tests must use " +
                "the BuildingHub_Test database.");
        }

        ConnectionString = builder.ConnectionString;

        JwtSigningKey = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        OtpPepper = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));
    }

    public Dictionary<string, string?> CreateSettings()
    {
        return new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] =
                ConnectionString,

            ["Jwt:Issuer"] =
                JwtIssuer,

            ["Jwt:Audience"] =
                JwtAudience,

            ["Jwt:SigningKey"] =
                JwtSigningKey,

            ["Jwt:AccessTokenExpirationMinutes"] =
                "15",

            ["Security:OtpPepper"] =
                OtpPepper,

            ["Session:RefreshTokenExpirationDays"] =
                "30",

            ["Session:AbsoluteSessionExpirationDays"] =
                "90"
        };
    }

    public override string ToString()
    {
        return nameof(ApiTestConfiguration);
    }
}