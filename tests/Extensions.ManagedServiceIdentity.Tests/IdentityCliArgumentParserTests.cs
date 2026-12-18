// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;

namespace Extensions.ManagedServiceIdentity.Tests;

public class IdentityCliArgumentParserTests
{
    [Fact]
    public void ParseTags_Null_ReturnsNull()
    {
        var tags = IdentityCliArgumentParser.ParseTags(null);

        Assert.Null(tags);
    }

    [Fact]
    public void ParseTags_EmptyArray_ReturnsNull()
    {
        var tags = IdentityCliArgumentParser.ParseTags([]);

        Assert.Null(tags);
    }

    [Fact]
    public void ParseTags_KeyValue_ReturnsDictionary()
    {
        var tags = IdentityCliArgumentParser.ParseTags(["env=test"]);

        Assert.Equal(new Dictionary<string, string> { ["env"] = "test" }, tags);
    }

    [Fact]
    public void ParseTags_Json_ReturnsDictionary()
    {
        var tags = IdentityCliArgumentParser.ParseTags(["""{"env":"test"}"""]);

        Assert.Equal(new Dictionary<string, string> { ["env"] = "test" }, tags);
    }

    [Fact]
    public void ParseTags_MissingSeparator_ThrowsInvalidInput()
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseTags(["novalue"]));

        Assert.Equal("Invalid dictionary entry 'novalue'. Expected KEY=VALUE format.", Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("=value")]
    [InlineData("   =value")]
    public void ParseTags_EmptyKey_ThrowsInvalidInput(string tag)
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseTags([tag]));

        Assert.Equal($"Invalid dictionary entry '{tag}'. Keys cannot be empty.", Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("""{"": "value"}""")]
    [InlineData("""{" ": "value"}""")]
    public void ParseTags_JsonEmptyKey_ThrowsInvalidInput(string tag)
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseTags([tag]));

        Assert.Equal("Invalid dictionary entry. Keys cannot be empty.", Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Fact]
    public void ParseResourceRestrictionProviders_Json_ReturnsProviders()
    {
        var providers = IdentityCliArgumentParser.ParseResourceRestrictionProviders(["""{"providers":["Microsoft.Compute"]}"""]);

        Assert.Equal(["Microsoft.Compute"], providers);
    }

    [Fact]
    public void ParseResourceRestrictionProviders_CommaSeparated_ReturnsProviders()
    {
        var providers = IdentityCliArgumentParser.ParseResourceRestrictionProviders(["Microsoft.Compute, Microsoft.Web"]);

        Assert.Equal(["Microsoft.Compute", "Microsoft.Web"], providers);
    }

    [Fact]
    public void ParseResourceRestrictionProviders_InvalidJson_ThrowsInvalidInput()
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseResourceRestrictionProviders(["{bad-json"]));

        Assert.StartsWith("Invalid resource restriction '{bad-json'.", Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("Microsoft.Compute")]
    [InlineData("Microsoft.DBforPostgreSQL")]
    [InlineData("Microsoft.Storage/storageAccounts")]
    [InlineData("Microsoft.Compute/virtualMachines/extensions")]
    public void ParseResourceRestrictionProviders_ValidValue_ReturnsValue(string value)
    {
        var providers = IdentityCliArgumentParser.ParseResourceRestrictionProviders([value]);

        Assert.Equal([value], providers);
    }

    [Theory]
    [InlineData("Compute")]
    [InlineData("Microsoft.")]
    [InlineData("Microsoft Compute")]
    [InlineData("Microsoft.Storage/")]
    [InlineData("1Microsoft.Compute")]
    public void ParseResourceRestrictionProviders_InvalidValue_ThrowsInvalidInput(string value)
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseResourceRestrictionProviders([value]));

        Assert.Equal(
            $"Invalid resource restriction '{value}'. {ResourceRestrictionValidator.ExpectedFormat}",
            Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Fact]
    public void ParseResourceRestrictionProviders_InvalidValueInJson_ThrowsInvalidInput()
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseResourceRestrictionProviders(["""{"providers":["Microsoft.Compute","bad value"]}"""]));

        Assert.StartsWith("Invalid resource restriction 'bad value'.", Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Fact]
    public void ParseResourceRestrictionProviders_WildcardSuffix_SuggestsNamespace()
    {
        Exception? exception = Record.Exception(() => IdentityCliArgumentParser.ParseResourceRestrictionProviders(["Microsoft.Storage/*"]));

        Assert.Equal(
            "Invalid resource restriction 'Microsoft.Storage/*'. Use 'Microsoft.Storage' without '/*' to restrict to the whole provider.",
            Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Fact]
    public void ParseResourceRestrictionProviders_EmptyJsonArray_ReturnsEmpty()
    {
        var providers = IdentityCliArgumentParser.ParseResourceRestrictionProviders(["""{"providers":[]}"""]);

        Assert.Empty(providers);
    }
}
