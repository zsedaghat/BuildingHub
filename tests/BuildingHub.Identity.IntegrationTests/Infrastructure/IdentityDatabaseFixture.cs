using Xunit;

namespace BuildingHub.Identity.IntegrationTests.Infrastructure;

public sealed class IdentityDatabaseFixture : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await IdentityTestDatabase.InitializeAsync();
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }
}