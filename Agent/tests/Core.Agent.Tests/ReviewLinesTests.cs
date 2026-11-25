// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Generic;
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
    private const string Note = ConsoleApprovalPrompt.UndeclaredNote;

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
        var steps = Steps("az vm show --name <vm-name> --resource-group rg1", "az vm start --name <vm-name> --resource-group rg1");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--name", "The VM name")));

        Assert.Equal(new[] { "--name <vm-name>: The VM name" }, lines);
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
    public void EntryWithNoPlaceholderInTheCommands_AddsNoLine()
    {
        var steps = Steps("az vm show --name vm1 --resource-group rg1");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--password", "Your password")));

        Assert.Empty(lines);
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
    public void PlaceholderForms_AreShownWithTheirFlag(string cmd, string expected)
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, null);

        Assert.Equal(new[] { $"{expected}: {Note}" }, lines);
    }

    [Fact]
    public void NoPlaceholders_NoDeclarations_NoLines()
    {
        Assert.Empty(ConsoleApprovalPrompt.BuildReviewLines(Steps("az vm list --resource-group rg1"), null, null));
        Assert.Empty(ConsoleApprovalPrompt.BuildReviewLines(null, null, null));
    }
}
