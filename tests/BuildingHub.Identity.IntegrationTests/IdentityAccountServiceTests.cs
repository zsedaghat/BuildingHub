using BuildingHub.Identity.IntegrationTests.Infrastructure;
using BuildingHub.Modules.Identity.Application.Abstractions;
using BuildingHub.Modules.Identity.Infrastructure.Identity;
using BuildingHub.Modules.Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using AppIdentityDbContext =
    BuildingHub.Modules.Identity.Infrastructure.Persistence.IdentityDbContext;

namespace BuildingHub.Identity.IntegrationTests;

[Collection(IdentityDatabaseCollection.Name)]
public sealed class IdentityAccountServiceTests
{
    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return null;
        }
    }

    private static (
        AppIdentityDbContext Db,
        UserManager<ApplicationUser> UserManager,
        IdentityAccountService Service) CreateSut()
    {
        var db = new AppIdentityDbContext(
            IdentityTestDatabase.CreateOptions());

        var store = new UserStore<
            ApplicationUser,
            IdentityRole<Guid>,
            AppIdentityDbContext,
            Guid>(db);

        var userManager = new UserManager<ApplicationUser>(
            store,
            Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            new IUserValidator<ApplicationUser>[]
            {
                new UserValidator<ApplicationUser>()
            },
            new IPasswordValidator<ApplicationUser>[]
            {
                new PasswordValidator<ApplicationUser>()
            },
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new EmptyServiceProvider(),
            NullLogger<UserManager<ApplicationUser>>.Instance);

        var service = new IdentityAccountService(
            userManager,
            db);

        return (db, userManager, service);
    }

    private static string NewPhone()
    {
        return "+989" +
            Random.Shared.NextInt64(100000000, 999999999);
    }

    [Fact]
    public async Task New_Phone_Should_Create_Account()
    {
        var (db, userManager, service) = CreateSut();
        var phone = NewPhone();

        try
        {
            var result =
                await service.GetOrCreateFromVerifiedPhoneAsync(
                    phone);

            Assert.NotEqual(Guid.Empty, result.UserId);
            Assert.True(result.IsNewlyCreated);

            var user = await userManager.FindByIdAsync(
                result.UserId.ToString());

            Assert.NotNull(user);
            Assert.Equal(phone, user.PhoneNumber);
            Assert.NotEqual(phone, user.UserName);
            Assert.StartsWith("user_", user.UserName);
            Assert.True(user.PhoneNumberConfirmed);
        }
        finally
        {
            var user = await userManager.Users
                .SingleOrDefaultAsync(
                    x => x.PhoneNumber == phone);

            if (user is not null)
                await userManager.DeleteAsync(user);

            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task Existing_Phone_Should_Return_Same_Account()
    {
        var (db, userManager, service) = CreateSut();
        var phone = NewPhone();

        try
        {
            var first =
                await service.GetOrCreateFromVerifiedPhoneAsync(
                    phone);

            var second =
                await service.GetOrCreateFromVerifiedPhoneAsync(
                    phone);

            Assert.Equal(first.UserId, second.UserId);

            Assert.True(first.IsNewlyCreated);
            Assert.False(second.IsNewlyCreated);

            Assert.Single(
                userManager.Users.Where(
                    x => x.PhoneNumber == phone));
        }
        finally
        {
            var user = await userManager.Users
                .SingleOrDefaultAsync(
                    x => x.PhoneNumber == phone);

            if (user is not null)
                await userManager.DeleteAsync(user);

            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task Existing_Unconfirmed_Phone_Should_Be_Confirmed()
    {
        var (db, userManager, service) = CreateSut();
        var phone = NewPhone();

        try
        {
            var existingUser = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = phone,
                PhoneNumber = phone,
                PhoneNumberConfirmed = false
            };

            var createResult =
                await userManager.CreateAsync(existingUser);

            Assert.True(createResult.Succeeded);

            var result =
                await service.GetOrCreateFromVerifiedPhoneAsync(
                    phone);

            Assert.Equal(existingUser.Id, result.UserId);
            Assert.False(result.IsNewlyCreated);

            var updatedUser = await userManager.FindByIdAsync(
                existingUser.Id.ToString());

            Assert.NotNull(updatedUser);
            Assert.True(updatedUser.PhoneNumberConfirmed);
        }
        finally
        {
            var user = await userManager.Users
                .SingleOrDefaultAsync(
                    x => x.PhoneNumber == phone);

            if (user is not null)
                await userManager.DeleteAsync(user);

            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task Concurrent_Requests_Should_Return_Same_Account()
    {
        var phone = NewPhone();

        var startGate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<IdentityAccountResolutionResult> ExecuteAsync()
        {
            var (db, _, service) = CreateSut();

            try
            {
                await startGate.Task;

                return await service
                    .GetOrCreateFromVerifiedPhoneAsync(phone);
            }
            finally
            {
                await db.DisposeAsync();
            }
        }

        try
        {
            var firstTask = Task.Run(ExecuteAsync);
            var secondTask = Task.Run(ExecuteAsync);

            // Release both requests together.
            startGate.SetResult(true);

            var results = await Task.WhenAll(
                firstTask,
                secondTask);

            // Both requests must resolve to the same account.
            Assert.Equal(
                results[0].UserId,
                results[1].UserId);

            // Exactly one request creates the account.
            Assert.Single(
                results,
                x => x.IsNewlyCreated);

            // The other request finds the existing account.
            Assert.Single(
                results,
                x => !x.IsNewlyCreated);

            await using var verifyDb =
                new AppIdentityDbContext(
                    IdentityTestDatabase.CreateOptions());

            var users = await verifyDb.Users
                .AsNoTracking()
                .Where(x => x.PhoneNumber == phone)
                .ToListAsync();

            Assert.Single(users);
        }
        finally
        {
            await using var cleanupDb =
                new AppIdentityDbContext(
                    IdentityTestDatabase.CreateOptions());

            await cleanupDb.Users
                .Where(x => x.PhoneNumber == phone)
                .ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Invalid_Phone_Should_Be_Rejected()
    {
        var (db, _, service) = CreateSut();

        try
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.GetOrCreateFromVerifiedPhoneAsync(
                    "09121234567"));
        }
        finally
        {
            await db.DisposeAsync();
        }
    }
}