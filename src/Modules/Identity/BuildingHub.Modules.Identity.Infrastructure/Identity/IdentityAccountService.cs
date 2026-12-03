
using System.Text.RegularExpressions;
using BuildingHub.Modules.Identity.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BuildingHub.Modules.Identity.Infrastructure.Identity;

public sealed class IdentityAccountService : IIdentityAccountService
{
    private static readonly Regex E164Pattern =
        new(@"^\+[1-9]\d{7,14}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly Persistence.IdentityDbContext _dbContext;

    public IdentityAccountService(
        UserManager<ApplicationUser> userManager,
        Persistence.IdentityDbContext dbContext)
    {
        _userManager = userManager;
        _dbContext = dbContext;
    }

    public async Task<IdentityAccountResolutionResult>
        GetOrCreateFromVerifiedPhoneAsync(
            string phoneE164,
            CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(phoneE164) ||
            !E164Pattern.IsMatch(phoneE164))
        {
            throw new ArgumentException(
                "A valid E.164 phone number is required.",
                nameof(phoneE164));
        }

        var existingUser = await FindByPhoneAsync(
            phoneE164,
            cancellationToken);

        if (existingUser is not null)
        {
            return await ConfirmExistingAccountAsync(
                existingUser,
                phoneE164);
        }

        return await CreateNewAccountAsync(
            phoneE164,
            cancellationToken);
    }

    private async Task<IdentityAccountResolutionResult>
        CreateNewAccountAsync(
            string phoneE164,
            CancellationToken cancellationToken)
    {
        var newUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),

            // Username is independent of phone number.
            UserName = $"user_{Guid.NewGuid():N}",

            PhoneNumber = phoneE164,
            PhoneNumberConfirmed = true
        };

        try
        {
            var createResult = await _userManager.CreateAsync(newUser);

            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    FormatErrors(createResult));
            }

            return new IdentityAccountResolutionResult(
                newUser.Id,
                true);
        }
        catch (DbUpdateException ex)
            when (IsUniqueViolation(ex))
        {
            // Detach the failed Added entity.
            _dbContext.Entry(newUser).State = EntityState.Detached;

            // Another request may have created this phone.
            var existingUser = await FindByPhoneAsync(
                phoneE164,
                cancellationToken);

            if (existingUser is not null)
            {
                return await ConfirmExistingAccountAsync(
                    existingUser,
                    phoneE164);
            }

            throw new InvalidOperationException(
                "A conflicting Identity account already exists.",
                ex);
        }
    }

    private async Task<ApplicationUser?> FindByPhoneAsync(
        string phoneE164,
        CancellationToken cancellationToken)
    {
        return await _userManager.Users
            .SingleOrDefaultAsync(
                x => x.PhoneNumber == phoneE164,
                cancellationToken);
    }

    private async Task<IdentityAccountResolutionResult>
        ConfirmExistingAccountAsync(
            ApplicationUser user,
            string phoneE164)
    {
        if (!user.PhoneNumberConfirmed)
        {
            user.PhoneNumberConfirmed = true;

            var updateResult = await _userManager.UpdateAsync(user);

            if (!updateResult.Succeeded)
            {
                throw new InvalidOperationException(
                    FormatErrors(updateResult));
            }
        }

        return new IdentityAccountResolutionResult(
            user.Id,
            false);
    }

    private static bool IsUniqueViolation(
        DbUpdateException exception)
    {
        return exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        };
    }

    private static string FormatErrors(IdentityResult result)
    {
        return string.Join(
            "; ",
            result.Errors.Select(
                error => $"{error.Code}: {error.Description}"));
    }
}
