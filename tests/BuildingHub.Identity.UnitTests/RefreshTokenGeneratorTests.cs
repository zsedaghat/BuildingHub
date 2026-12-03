using System;
using System.Collections.Generic;
using BuildingHub.Modules.Identity.Infrastructure.Authentication;
using Xunit;

namespace BuildingHub.Identity.UnitTests;

public sealed class RefreshTokenGeneratorTests
{
    private readonly RefreshTokenGenerator _generator = new();

    [Fact]
    public void Generate_Should_Return_NonEmpty_Token_And_Hash()
    {
        var result = _generator.Generate();

        Assert.False(string.IsNullOrWhiteSpace(result.Token));
        Assert.False(string.IsNullOrWhiteSpace(result.TokenHash));
    }

    [Fact]
    public void Generate_Should_Return_43_Character_Token()
    {
        var result = _generator.Generate();

        Assert.Equal(43, result.Token.Length);
    }

    [Fact]
    public void Generate_Should_Return_Base64Url_Token()
    {
        var result = _generator.Generate();

        Assert.Matches(
            @"^[A-Za-z0-9_-]{43}$",
            result.Token);
    }

    [Fact]
    public void Generate_Should_Return_32_Random_Bytes()
    {
        var result = _generator.Generate();

        var base64 = result.Token
            .Replace('-', '+')
            .Replace('_', '/') + "=";

        var bytes = Convert.FromBase64String(base64);

        Assert.Equal(32, bytes.Length);
    }

    [Fact]
    public void Generate_Should_Return_Valid_Sha256_Hash()
    {
        var result = _generator.Generate();

        Assert.Matches(
            @"^[0-9a-f]{64}$",
            result.TokenHash);
    }

    [Fact]
    public void Generated_Hash_Should_Match_Token()
    {
        var result = _generator.Generate();

        var calculatedHash = _generator.Hash(result.Token);

        Assert.Equal(
            result.TokenHash,
            calculatedHash);
    }

    [Fact]
    public void Hash_Should_Return_Same_Result_For_Same_Token()
    {
        const string token = "sample-refresh-token";

        var firstHash = _generator.Hash(token);
        var secondHash = _generator.Hash(token);

        Assert.Equal(firstHash, secondHash);
    }

    [Fact]
    public void Hash_Should_Match_Known_Sha256_Value()
    {
        const string expected =
            "ba7816bf8f01cfea414140de5dae2223" +
            "b00361a396177a9cb410ff61f20015ad";

        var actual = _generator.Hash("abc");

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Hash_Should_Return_Different_Values_For_Different_Tokens()
    {
        var firstHash = _generator.Hash("token-one");
        var secondHash = _generator.Hash("token-two");

        Assert.NotEqual(firstHash, secondHash);
    }

    [Fact]
    public void Generate_Should_Not_Produce_Duplicate_Tokens()
    {
        var tokens = new HashSet<string>();
        var hashes = new HashSet<string>();

        for (var i = 0; i < 1000; i++)
        {
            var result = _generator.Generate();

            Assert.True(tokens.Add(result.Token));
            Assert.True(hashes.Add(result.TokenHash));
        }
    }

    [Fact]
    public void Hash_Should_Reject_Null_Token()
    {
        Assert.Throws<ArgumentNullException>(() =>
            _generator.Hash(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void Hash_Should_Reject_Empty_Or_Whitespace_Token(
        string token)
    {
        Assert.Throws<ArgumentException>(() =>
            _generator.Hash(token));
    }

    [Fact]
    public void Result_ToString_Should_Not_Expose_Secrets()
    {
        var result = _generator.Generate();

        var text = result.ToString()!;

        Assert.DoesNotContain(result.Token, text);
        Assert.DoesNotContain(result.TokenHash, text);
    }
}