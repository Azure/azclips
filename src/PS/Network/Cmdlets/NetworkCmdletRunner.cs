// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Management.Automation;
using Core.Abstractions;
using Core.DependencyInjection;

namespace Microsoft.Azure.Azclips.Cmdlets.Network;

/// <summary>The steps that all Network cmdlets share.</summary>
internal static class NetworkCmdletRunner
{
    /// <summary>
    /// Returns the arguments that the user gave. An explicit <c>-Switch:$false</c> counts as given.
    /// A null value does not.
    /// </summary>
    internal static Dictionary<string, object> GivenArguments(
        this PSCmdlet cmdlet,
        params ReadOnlySpan<(string Name, object? Value)> arguments)
    {
        Dictionary<string, object> given = new();
        foreach ((string name, object? value) in arguments)
        {
            if (value is not null && cmdlet.MyInvocation.BoundParameters.ContainsKey(name))
            {
                given.Add(name, value is SwitchParameter flag ? flag.ToBool() : value);
            }
        }

        return given;
    }

    /// <summary>
    /// Asks for confirmation of a delete. <paramref name="force"/> skips the question, but
    /// <c>-WhatIf</c> and <c>$WhatIfPreference</c> still stop the delete.
    /// </summary>
    internal static bool ShouldRemove(this PSCmdlet cmdlet, string target, bool force)
    {
        object? whatIf = cmdlet.MyInvocation.BoundParameters.TryGetValue("WhatIf", out object? bound)
            ? bound
            : cmdlet.GetVariableValue("WhatIfPreference");
        return (force && !LanguagePrimitives.IsTrue(whatIf)) || cmdlet.ShouldProcess(target, "Remove");
    }

    /// <summary>Runs one command of the Network extension and waits for the end.</summary>
    internal static void Run(
        this PSCmdlet cmdlet,
        IEngine engine,
        string commandName,
        Dictionary<string, object> arguments,
        OutputStreams streams,
        CancellationToken cancellationToken)
    {
        var telemetryService = AzclipsServiceProvider.GetRequiredService<ITelemetryService>();
        using var activity = telemetryService.StartRootActivity();

        CommandInfo command = cmdlet.MyInvocation.MyCommand;
        CommandInvocation invocation = new(
            "Network", commandName, arguments, false, command.ModuleName, command.Version?.ToString());
        telemetryService.TagInvocation(invocation);

        using ISession session = engine.OpenExecutionSession(invocation, streams, cancellationToken);
        session.Run();
    }
}
