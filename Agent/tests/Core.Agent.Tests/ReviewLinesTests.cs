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
/// "Values to review before running" block. Each placeholder in the step commands gets a
/// line that shows the placeholder alone; the plan's placeholders entries only describe them.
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
            $"<correct-resource-group-name>: {Note}",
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
            "<admin-password>: Your password",
            "--location eastus: A common region",
        }, lines);
    }

    [Fact]
    public void ListedPlaceholder_IsShownOnce()
    {
        var steps = Steps("az vm show --name <vm-name> --resource-group rg1", "az vm start --name <vm-name> --resource-group rg1");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--name", "The VM name")));

        Assert.Equal(new[] { "<vm-name>: The VM name" }, lines);
    }

    [Fact]
    public void Description_GoesToThePlaceholder_NotToAnEarlierRealValueOfTheSameFlag()
    {
        var steps = Steps(
            "az group show --name azclips-test-rg",
            "az vm list --resource-group azclips-test-rg",
            "az vm show --name <vm-name> --resource-group azclips-test-rg");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--name", "The VM name from the list")));

        Assert.Equal(new[] { "<vm-name>: The VM name from the list" }, lines);
    }

    [Fact]
    public void EntryNamingThePlaceholderItself_DescribesIt()
    {
        var steps = Steps("az network vnet show --name <vnet-name> --resource-group <resource-group>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, null, Needs(("<vnet-name>", "The VNet name"), ("<resource-group>", "Its group")));

        Assert.Equal(new[] { "<vnet-name>: The VNet name", "<resource-group>: Its group" }, lines);
    }

    [Fact]
    public void PositionalPlaceholderNamedByItsEntry_IsDescribed()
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

        Assert.Equal(new[] { "<group-name>: The group name", "<vm-name>: The VM name" }, lines);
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
    }

    [Fact]
    public void EntryFlagNotDirectlyBeforeThePlaceholder_ShowsTheWholeValueThatHoldsIt()
    {
        var steps = Steps("az vm list --query \"[?contains(name, 'x --name <vm-name> y')]\"");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs(("--query", "The filter")));

        Assert.Equal(new[] { "--query \"[?contains(name, 'x --name <vm-name> y')]\": The filter" }, lines);
    }

    [Fact]
    public void PlaceholderMentionedOnlyInADescription_StillGetsItsOwnLine()
    {
        var steps = Steps("az group show --name <group-name> --subscription-id <subscription-id>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            steps, null, Needs(("--name", "Choose <subscription-id> after confirming the group")));

        Assert.Equal(new[]
        {
            "<group-name>: Choose <subscription-id> after confirming the group",
            $"<subscription-id>: {Note}",
        }, lines);
    }

    [Fact]
    public void PlaceholderMentionedOnlyInADefaultsNote_StillGetsItsOwnLine()
    {
        var steps = Steps("az vm show --name vm1 --subscription-id <subscription-id>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, Defaults(("--name", "Choose <subscription-id>")), null);

        Assert.Equal(new[] { "--name vm1: Choose <subscription-id>", $"<subscription-id>: {Note}" }, lines);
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
    [InlineData("az vm show --name=<vm-name>", "<vm-name>")]
    [InlineData("az vm show --name \"<vm-name>\"", "<vm-name>")]
    [InlineData("az rest --uri https://x/{{subscription}}/y", "{{subscription}}")]
    [InlineData("az vm create --admin-password YOUR_PASSWORD", "YOUR_PASSWORD")]
    [InlineData("az network nic create --name <vm-name>-nic", "<vm-name>")]
    [InlineData("az extension add --path \"<extension-name> package.nupkg\"", "<extension-name>")]
    public void PlaceholderForms_AreShownAlone(string cmd, string expected)
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, null);

        Assert.Equal(new[] { $"{expected}: {Note}" }, lines);
    }

    [Theory]
    [InlineData("--NAME")]
    [InlineData("name")]
    [InlineData("<VM-NAME>")]
    public void EntryFlag_MatchesIgnoringCaseAndLeadingDashes(string flag)
    {
        var steps = Steps("az group show --name real-group", "az vm show --name <vm-name>");

        var lines = ConsoleApprovalPrompt.BuildReviewLines(steps, null, Needs((flag, "The VM name")));

        Assert.Equal(new[] { "<vm-name>: The VM name" }, lines);
        Assert.Equal(new[] { "<vm-name>: The VM name" },
            ConsoleApprovalPrompt.BuildReviewLines(Steps("az vm show --name=<vm-name>"), null, Needs((flag, "The VM name"))));
    }

    [Theory]
    [InlineData("az vm create --admin-password <YOUR_PASSWORD>", "<YOUR_PASSWORD>", "YOUR_PASSWORD")]
    [InlineData("az vm show --name {{<vm-name>}}", "{{<vm-name>}}", "<vm-name>")]
    public void NestedPlaceholders_GetOneLine(string cmd, string outer, string inner)
    {
        Assert.Equal(new[] { $"{outer}: {Note}" }, ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, null));
        Assert.Equal(new[] { $"{inner}: Fill it in" },
            ConsoleApprovalPrompt.BuildReviewLines(Steps(cmd), null, Needs((inner, "Fill it in"))));
    }

    [Fact]
    public void PlaceholdersDifferingOnlyInCase_GetOneLine()
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az vm show --name <vm-name>", "az vm start --name <VM-NAME>"), null, null);

        Assert.Equal(new[] { $"<vm-name>: {Note}" }, lines);
    }

    [Fact]
    public void PlaceholdersOfDifferentForms_AreListedInCommandOrder()
    {
        var lines = ConsoleApprovalPrompt.BuildReviewLines(
            Steps("az rest --method <method> --uri https://x/{{subscription}}/y"), null, null);

        Assert.Equal(new[] { $"<method>: {Note}", $"{{{{subscription}}}}: {Note}" }, lines);
    }

    [Fact]
    public void FindAll_ReturnsEachPlaceholderOnceInOrder()
    {
        var found = PlaceholderDetector.FindAll("az vm show --name <vm-name> --uri {{sub}} --resource-group <VM-NAME>");

        Assert.Equal(new[] { "<vm-name>", "{{sub}}" }, found.Select(m => m.Value));
    }

    [Fact]
    public void NoPlaceholders_NoDeclarations_NoLines()
    {
        Assert.Empty(ConsoleApprovalPrompt.BuildReviewLines(Steps("az vm list --resource-group rg1"), null, null));
        Assert.Empty(ConsoleApprovalPrompt.BuildReviewLines(null, null, null));
    }
}
