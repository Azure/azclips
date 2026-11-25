// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Core.Agent.Hooks;
using Core.Agent.Hosting;
using Xunit;

namespace Core.Agent.Tests;

/// <summary>
/// Unit tests for <see cref="ConsoleApprovalPrompt.BuildReviewLines"/>: the lines of the
/// "Values to review before running" block. Placeholder lines come from the placeholders in
/// the step commands; the plan's placeholders entries only describe them.
/// </summary>
public class ReviewLinesTests
{
    private const string Note = "Added by AI. Please check before running.";

    private static IReadOnlyList<ConsoleApprovalPrompt.PlanStep> Steps(params string[] cmds)
    {
        var list = new List<ConsoleApprovalPrompt.PlanStep>();
        for (var i = 0; i < cmds.Length; i++)
            list.Add(new ConsoleApprovalPrompt.PlanStep(i + 1, "step", cmds[i]));
        return list;
    }

    private static ConsoleApprovalPrompt.UserInputNeed[] Needs(params (string Flag, string Description)[] needs) =>
        System.Array.ConvertAll(needs, n => new ConsoleApprovalPrompt.UserInputNeed(n.Flag, n.Description));

    private static ConsoleApprovalPrompt.ChosenDefault[] Defaults(params (string Flag, string Note)[] defaults) =>
        System.Array.ConvertAll(defaults, d => new ConsoleApprovalPrompt.ChosenDefault(d.Flag, d.Note));

    [Fact]
    public void UnlistedPlaceholder_IsAddedLast()
    {
        var steps = Steps(
            "az group list --subscription-id 6b08",
            "az group show --name <correct-resource-group-name> --subscription-id 6b08");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, Defaults(("--subscription-id", "Pinned to the current subscription")), null);

        Assert.Equal(new[]
        {
            "--subscription-id 6b08: Pinned to the current subscription",
            $"--name <correct-resource-group-name>: {Note}",
        }, lines);
    }

    [Fact]
    public void Placeholders_ComeBeforeDefaults()
    {
        var steps = Steps("az vm create --name vm1 --location eastus --admin-password <admin-password>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, Defaults(("--location", "A common region")), Needs(("--admin-password", "Your password")));

        Assert.Equal(new[]
        {
            "--admin-password <admin-password>: Your password",
            "--location eastus: A common region",
        }, lines);
    }

    [Fact]
    public void ListedPlaceholder_IsShownOnce()
    {
        var steps = Steps("az vm show --name <vm-name> --resource-group rg1", "az vm start --name <VM-NAME> --resource-group rg1");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--name", "The VM name")));

        Assert.Equal(new[] { "--name <vm-name>: The VM name" }, lines);

        var spaced = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az vm show --name '{{vm  name}}' --resource-group '{{vm name}}'"), null, Needs(("--name", "The VM")));

        Assert.Equal(new[] { "--name {{vm name}}: The VM" }, spaced);
    }

    [Fact]
    public void Description_GoesToThePlaceholder_NotToAnEarlierRealValueOfTheSameFlag()
    {
        var steps = Steps(
            "az group show --name azclips-test-rg",
            "az vm list --resource-group azclips-test-rg",
            "az vm show --name <vm-name> --resource-group azclips-test-rg");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--name", "The VM name from the list")));

        Assert.Equal(new[] { "--name <vm-name>: The VM name from the list" }, lines);
    }

    [Fact]
    public void EntryNamingThePlaceholderItself_IsShownWithItsFlag()
    {
        var steps = Steps("az network vnet show --name <vnet-name> --resource-group <resource-group>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, null, Needs(("<vnet-name>", "The VNet name"), ("<resource-group>", "Its group")));

        Assert.Equal(new[]
        {
            "--name <vnet-name>: The VNet name",
            "--resource-group <resource-group>: Its group",
        }, lines);
    }

    [Fact]
    public void PositionalPlaceholderNamedByItsEntry_IsShownAlone()
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az account --help", "az account <supported-subcommand>"), null,
            Needs(("<supported-subcommand>", "A subcommand from the help")));

        Assert.Equal(new[] { "<supported-subcommand>: A subcommand from the help" }, lines);
    }

    [Fact]
    public void TwoPlaceholdersOnTheSameFlag_TakeTheEntriesInOrder()
    {
        var steps = Steps("az group show --name <group-name>", "az vm show --name <vm-name> --resource-group <group-name>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, null, Needs(("--name", "The group name"), ("--name", "The VM name")));

        Assert.Equal(new[]
        {
            "--name <group-name>: The group name",
            "--name <vm-name>: The VM name",
        }, lines);
    }

    [Fact]
    public void EntryWithNoPlaceholderInTheCommands_ShowsItsFlagAsTheCommandHasIt()
    {
        var steps = Steps("az config get --key agent.provider");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, null, Needs(("--key", "The key to read"), ("--password", "Your password")));

        Assert.Equal(new[]
        {
            "--key agent.provider: The key to read",
            "--password <password>: Your password",
        }, lines);

        var tabbed = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--\tpassword", "Your password")));

        Assert.Equal(new[] { "-- password <password>: Your password" }, tabbed);
    }

    [Fact]
    public void PlaceholderMentionedOnlyInADescription_StillGetsItsOwnLine()
    {
        var steps = Steps("az group show --name <group-name> --subscription-id <subscription-id>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, null, Needs(("--name", "Choose <subscription-id> after confirming the group")));

        Assert.Equal(new[]
        {
            "--name <group-name>: Choose <subscription-id> after confirming the group",
            $"--subscription-id <subscription-id>: {Note}",
        }, lines);
    }

    [Fact]
    public void PlaceholderAlreadyShownByADefaultsLine_IsNotAddedAgain()
    {
        var steps = Steps("az vm deallocate --name vm1 --resource-group <resource-group>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, Defaults(("--resource-group", "The group that holds the VM")), null);

        Assert.Equal(new[] { "--resource-group <resource-group>: The group that holds the VM" }, lines);
    }

    [Theory]
    [InlineData("az config set core.output <value>", "<value>")]
    [InlineData("az vm show --name=<vm-name>", "--name <vm-name>")]
    [InlineData("az vm show --name \"<vm-name>\"", "--name <vm-name>")]
    [InlineData("az vm show -n <vm-name>", "-n <vm-name>")]
    [InlineData("az rest --uri https://x/{{subscription}}/y", "{{subscription}}")]
    [InlineData("az vm create --admin-password YOUR_PASSWORD", "--admin-password YOUR_PASSWORD")]
    [InlineData("az vm show --name '<vm-name>' --resource-group rg1", "--name <vm-name>")]
    [InlineData("az network nic create --name <vm-name>-nic", "<vm-name>")]
    [InlineData("az extension add --path <path-to-extension>.nupkg", "<path-to-extension>")]
    public void PlaceholderForms_AreShownWithTheirFlag(string cmd, string expected)
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, null);

        Assert.Equal(new[] { $"{expected}: {Note}" }, lines);
    }

    [Fact]
    public void PlaceholderInsideAValue_IsDescribedByAnEntryNamingIt_AndAFlagEntryShowsTheWholeValue()
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az extension add --path .\\<extension-name>.<version>.nupkg"), null,
            Needs(("<extension-name>", "The extension package name"), ("--path", "The package file")));

        Assert.Equal(new[]
        {
            "<extension-name>: The extension package name",
            "--path .\\<extension-name>.<version>.nupkg: The package file",
        }, lines);

        var quoted = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az extension add --path \"<extension-name> package.nupkg\""), null, Needs(("--path", "The package file")));

        Assert.Equal(new[] { "--path \"<extension-name> package.nupkg\": The package file" }, quoted);

        var prefixed = ConsoleApprovalPrompt.BuildReviewLines(Steps("az extension add --path =YOUR_PACKAGE"), null, null);

        Assert.Equal(new[] { $"YOUR_PACKAGE: {Note}" }, prefixed);
    }

    [Theory]
    [InlineData("--NAME")]
    [InlineData("name")]
    [InlineData("<VM-NAME>")]
    public void EntryFlag_MatchesIgnoringCaseAndLeadingDashes(string flag)
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az group show --name real-group", "az vm show --name <vm-name>"), null, Needs((flag, "The VM name")));

        Assert.Equal(new[] { "--name <vm-name>: The VM name" }, lines);
    }

    [Theory]
    [InlineData("az vm create --admin-password <YOUR_PASSWORD>", "--admin-password <YOUR_PASSWORD>")]
    [InlineData("az vm show --name {{<vm-name>}}", "--name {{<vm-name>}}")]
    public void PlaceholderInsideAShownPlaceholder_IsNotAddedAgain(string cmd, string shown)
    {
        var described = ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, Needs((shown.Split(' ')[0], "Fill it in")));
        Assert.Equal(new[] { $"{shown}: Fill it in" }, described);

        var undescribed = ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, null);
        Assert.Equal(new[] { $"{shown}: {Note}" }, undescribed);

        var inner = PlaceholderDetector.FindAll(cmd)[^1].Value;
        var innerDescribed = ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, Needs((inner, "Fill it in")));
        Assert.Equal(new[] { $"{inner}: Fill it in" }, innerDescribed);
    }

    [Fact]
    public void PlaceholderMentionedOnlyInADefaultsNote_StillGetsItsOwnLine()
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az vm show --name vm1 --subscription-id <subscription-id>"),
            Defaults(("--name", "Choose <subscription-id>")), null);

        Assert.Equal(new[]
        {
            "--name vm1: Choose <subscription-id>",
            $"--subscription-id <subscription-id>: {Note}",
        }, lines);
    }

    [Fact]
    public void PlaceholdersOfDifferentForms_AreListedInCommandOrder()
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az rest --name <vm-name> --uri {{subscription}} --admin-password YOUR_PASSWORD"), null, null);

        Assert.Equal(new[]
        {
            $"--name <vm-name>: {Note}",
            $"--uri {{{{subscription}}}}: {Note}",
            $"--admin-password YOUR_PASSWORD: {Note}",
        }, lines);
    }

    [Fact]
    public void FindAll_ReturnsEachMatchOnceInOrder()
    {
        var found = PlaceholderDetector.FindAll("az vm show --name <vm-name> --uri {{sub}} --resource-group <vm-name>");

        Assert.Equal(new[] { "<vm-name>", "{{sub}}" }, found.Select(m => m.Value));
        Assert.Equal(new[] { 18, 34 }, found.Select(m => m.Index));
    }

    [Fact]
    public void NoPlaceholders_NoDeclarations_NoLines()
    {
        Assert.Empty(ConsoleApprovalPrompt.BuildReviewLines(Steps("az vm list --resource-group rg1"), null, null));
        Assert.Empty(ConsoleApprovalPrompt.BuildReviewLines(null, null, null));
    }
}
