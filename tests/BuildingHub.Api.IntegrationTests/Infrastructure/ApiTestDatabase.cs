using BuildingHub.Modules.Accounting.Infrastructure.Persistence;
using BuildingHub.Modules.Community.Infrastructure.Persistence;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using BuildingHub.Modules.Reference.Infrastructure.Persistence;
using BuildingHub.Modules.Tenancy.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BuildingHub.Api.IntegrationTests.Infrastructure;

public static class ApiTestDatabase
{
    public static void EnsureSafeConnections(
        IServiceProvider serviceProvider,
        string expectedConnectionString)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        using var scope = serviceProvider.CreateScope();

        var services = scope.ServiceProvider;

        EnsureSafeConnection(
            services.GetRequiredService<IdentityDbContext>(),
            expectedConnectionString);

        EnsureSafeConnection(
            services.GetRequiredService<CommunityDbContext>(),
            expectedConnectionString);

        EnsureSafeConnection(
            services.GetRequiredService<AccountingDbContext>(),
            expectedConnectionString);

        EnsureSafeConnection(
            services.GetRequiredService<TenancyDbContext>(),
            expectedConnectionString);

        EnsureSafeConnection(
            services.GetRequiredService<ReferenceDbContext>(),
            expectedConnectionString);
    }

    private static void EnsureSafeConnection(
        DbContext dbContext,
        string expectedConnectionString)
    {
        var actualConnectionString =
            dbContext.Database.GetConnectionString();

        if (string.IsNullOrWhiteSpace(actualConnectionString))
        {
            throw new InvalidOperationException(
                $"{dbContext.GetType().Name} has no connection string.");
        }

        var actual =
            new NpgsqlConnectionStringBuilder(
                actualConnectionString);

        var expected =
            new NpgsqlConnectionStringBuilder(
                expectedConnectionString);

        if (!string.Equals(
                actual.Database,
                ApiTestConfiguration.DatabaseName,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{dbContext.GetType().Name} is not configured " +
                "to use the test database.");
        }

        if (!actual.EquivalentTo(expected))
        {
            throw new InvalidOperationException(
                $"{dbContext.GetType().Name} has an unexpected " +
                "database connection configuration.");
        }
    }
}