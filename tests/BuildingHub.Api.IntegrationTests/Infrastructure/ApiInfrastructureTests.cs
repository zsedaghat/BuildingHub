using System.Net;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BuildingHub.Api.IntegrationTests.Infrastructure;

public sealed class ApiInfrastructureTests
    : IClassFixture<BuildingHubApiFactory>
{
    private readonly BuildingHubApiFactory _factory;

    public ApiInfrastructureTests(
        BuildingHubApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Api_Should_Start_Successfully()
    {
        using var client = _factory.CreateHttpsClient();

        using var response = await client.GetAsync("/");

        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var content =
            await response.Content.ReadAsStringAsync();

        Assert.Equal(
            "BuildingHub API is running!",
            content);
    }

    [Fact]
    public void Api_Should_Run_In_Development_Environment()
    {
        var environment = _factory.Services
            .GetRequiredService<IWebHostEnvironment>();

        Assert.True(environment.IsDevelopment());
    }

    [Fact]
    public void All_DbContexts_Should_Use_Test_Database()
    {
        var configuration = _factory.Services
            .GetRequiredService<IConfiguration>();

        var connectionString =
            configuration.GetConnectionString(
                "DefaultConnection");

        Assert.False(
            string.IsNullOrWhiteSpace(connectionString));

        var expectedConfiguration =
            new ApiTestConfiguration();

        ApiTestDatabase.EnsureSafeConnections(
            _factory.Services,
            expectedConfiguration.ConnectionString);
    }

    [Fact]
    public async Task Identity_Database_Should_Be_Reachable()
    {
        var expectedConfiguration =
            new ApiTestConfiguration();

        ApiTestDatabase.EnsureSafeConnections(
            _factory.Services,
            expectedConfiguration.ConnectionString);

        using var scope =
            _factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<IdentityDbContext>();

        await dbContext.Database.OpenConnectionAsync();

        try
        {
            Assert.Equal(
                System.Data.ConnectionState.Open,
                dbContext.Database.GetDbConnection().State);
        }
        finally
        {
            await dbContext.Database.CloseConnectionAsync();
        }
    }

    [Fact]
    public void SmsSender_Should_Be_Replaced_With_Fake()
    {
        using var scope =
            _factory.Services.CreateScope();

        var senders = scope.ServiceProvider
            .GetServices<ISmsSender>()
            .ToArray();

        var sender = Assert.Single(senders);

        Assert.IsType<FakeSmsSender>(sender);

        Assert.Same(
            _factory.SmsSender,
            sender);
    }

    [Fact]
    public void FakeSmsSender_Should_Be_Shared_Across_Scopes()
    {
        using var firstScope =
            _factory.Services.CreateScope();

        using var secondScope =
            _factory.Services.CreateScope();

        var firstSender = firstScope.ServiceProvider
            .GetRequiredService<ISmsSender>();

        var secondSender = secondScope.ServiceProvider
            .GetRequiredService<ISmsSender>();

        Assert.Same(firstSender, secondSender);

        Assert.Same(
            _factory.SmsSender,
            firstSender);
    }

    [Fact]
    public async Task FakeSmsSender_Should_Capture_Otp()
    {
        var sender = new FakeSmsSender();

        const string phone = "+989123456789";
        const string firstCode = "123456";
        const string secondCode = "654321";

        await sender.SendOtpAsync(
            phone,
            firstCode);

        await sender.SendOtpAsync(
            phone,
            secondCode);

        Assert.Equal(
            2,
            sender.GetMessageCount(phone));

        Assert.Equal(
            secondCode,
            sender.GetLatestCode(phone));

        sender.Clear();

        Assert.Equal(
            0,
            sender.GetMessageCount(phone));
    }

    [Fact]
    public async Task Protected_Endpoint_Should_Reject_Anonymous_Request()
    {
        using var client =
            _factory.CreateHttpsClient();

        using var response = await client.GetAsync(
            "/_dev/auth-check");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Fact]
    public void Configuration_Should_Target_Test_Database()
    {
        var configuration =
            new ApiTestConfiguration();

        var builder =
            new NpgsqlConnectionStringBuilder(
                configuration.ConnectionString);

        Assert.Equal(
            ApiTestConfiguration.DatabaseName,
            builder.Database);
    }
}