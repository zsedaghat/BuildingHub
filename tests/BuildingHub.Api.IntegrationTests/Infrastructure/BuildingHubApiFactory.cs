using BuildingHub.Modules.Identity.Application.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace BuildingHub.Api.IntegrationTests.Infrastructure;

public sealed class BuildingHubApiFactory
    : WebApplicationFactory<Program>
{
    private readonly ApiTestConfiguration _configuration;

    public FakeSmsSender SmsSender { get; } = new();

    public BuildingHubApiFactory()
    {
        _configuration = new ApiTestConfiguration();
    }

    protected override IHost CreateHost(
        IHostBuilder builder)
    {
        // Apply test settings before Program executes.
        builder.ConfigureHostConfiguration(
            configurationBuilder =>
            {
                configurationBuilder.AddInMemoryCollection(
                    _configuration.CreateSettings());
            });

        var host = builder.Build();

        try
        {
            ApiTestDatabase.EnsureSafeConnections(
                host.Services,
                _configuration.ConnectionString);

            host.Start();

            return host;
        }
        catch
        {
            host.Dispose();

            throw;
        }
    }

    protected override void ConfigureWebHost(
        IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration(
            (_, configurationBuilder) =>
            {
                configurationBuilder.AddInMemoryCollection(
                    _configuration.CreateSettings());
            });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISmsSender>();

            services.AddSingleton<ISmsSender>(
                SmsSender);
        });
    }

    public HttpClient CreateHttpsClient()
    {
        return CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
    }
}