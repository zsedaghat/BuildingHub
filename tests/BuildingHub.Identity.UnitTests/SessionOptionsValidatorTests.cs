using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class SessionOptionsValidatorTests
{
    private readonly SessionOptionsValidator _validator = new();

    [Fact]
    public void Default_Options_Should_Be_Valid()
    {
        var options = new SessionOptions();

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded);
        Assert.Equal(30, options.RefreshTokenExpirationDays);
        Assert.Equal(90, options.AbsoluteSessionExpirationDays);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(7, 30)]
    [InlineData(30, 90)]
    [InlineData(90, 90)]
    [InlineData(90, 365)]
    public void Valid_Options_Should_Pass_Validation(
        int refreshDays,
        int sessionDays)
    {
        var options = new SessionOptions
        {
            RefreshTokenExpirationDays = refreshDays,
            AbsoluteSessionExpirationDays = sessionDays
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(91)]
    public void Invalid_Refresh_Token_Expiration_Should_Fail(
        int refreshDays)
    {
        var options = new SessionOptions
        {
            RefreshTokenExpirationDays = refreshDays,
            AbsoluteSessionExpirationDays = 90
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);

        Assert.Contains(
            "Session:RefreshTokenExpirationDays must be between 1 and 90.",
            result.Failures!);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(366)]
    public void Invalid_Absolute_Session_Expiration_Should_Fail(
        int sessionDays)
    {
        var options = new SessionOptions
        {
            RefreshTokenExpirationDays = 30,
            AbsoluteSessionExpirationDays = sessionDays
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);

        Assert.Contains(
            "Session:AbsoluteSessionExpirationDays must be between 1 and 365.",
            result.Failures!);
    }

    [Fact]
    public void Refresh_Token_Expiration_Should_Not_Exceed_Session_Expiration()
    {
        var options = new SessionOptions
        {
            RefreshTokenExpirationDays = 30,
            AbsoluteSessionExpirationDays = 20
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);

        Assert.Contains(
            "Refresh token expiration cannot exceed absolute session expiration.",
            result.Failures!);
    }

    [Fact]
    public void Validator_Should_Return_All_Validation_Errors()
    {
        var options = new SessionOptions
        {
            RefreshTokenExpirationDays = 91,
            AbsoluteSessionExpirationDays = 0
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);

        Assert.Equal(3, result.Failures!.Count());
    }
}