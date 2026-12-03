// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Accounts;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;

namespace Extensions.Accounts.Tests;

public class OpenSurveyTests
{
    [Theory]
    [InlineData("2.80.0", "2.80.0")]
    [InlineData("1.0.0-preview+build &test", "1.0.0-preview%2Bbuild%20%26test")]
    public void CreateStartInfo_UsesProvidedProductVersionAndSystemShell(string productVersion, string encodedVersion)
    {
        var startInfo = OpenSurveyProcessor.CreateStartInfo(productVersion);
        Assert.Equal(
            $"https://aka.ms/azclipsfeedback?rea2af1a1b73d4b38969cd14f4757cabc={encodedVersion}",
            startInfo.FileName);
        Assert.True(startInfo.UseShellExecute);
        Assert.Equal(AccountsLinks.Survey(productVersion), startInfo.FileName);
    }

    [Fact]
    public void Survey_EncodesProvidedVersion()
    {
        Assert.EndsWith("=2.80.0", AccountsLinks.Survey("2.80.0"));
        Assert.EndsWith("=0.1.4", AccountsLinks.Survey("0.1.4"));
    }

    [Theory]
    [InlineData(ClientType.CLI, "survey")]
    [InlineData(ClientType.PowerShell, "Open-AzSurvey")]
    public void CommandSurface_UsesOpenSurveyProcessor(ClientType clientType, string commandName)
    {
        var metadata = new ExtensionIndex().GetCommandMetadata(commandName, clientType);

        Assert.Equal(typeof(OpenSurveyProcessor), metadata.ProcessorType);
        Assert.Empty(metadata.Parameters);
    }
}
