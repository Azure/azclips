// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Management.Automation;
using Core.Abstractions;
using Core.Abstractions.Runtime.Handler;
using Core.DependencyInjection;
using Core.Telemetry;
using Microsoft.Azure.Azclips.Cmdlets.Accounts.Telemetry;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Azure.Azclips.Cmdlets.Accounts;

public class ModuleInitializer : IModuleAssemblyInitializer, IModuleAssemblyCleanup
{
    private const string FirstPartyApplicationId = "1950a258-227b-4e31-a9cf-717495945fc2";
    private readonly AzclipsServiceProviderHost _serviceProviderHost = new();

    public void OnImport()
    {
        var clock = TimeProvider.System;
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, clock);
        var importKind = ImportTelemetry.NextImportKind();

        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
            _serviceProviderHost.PrependRegistration(services =>
                services.AddSingleton<ITelemetrySender, DirectTelemetrySender>());

            _serviceProviderHost.OverrideRegistration(services =>
            {
                services.AddSingleton<IArgumentParsingProvider, PSArgumentParsingProvider>();
                services.AddSingleton<ITelemetryProvider, PSTelemetryProvider>();
                services.AddSingleton<IUserAgentHandler, PSUserAgentHandler>();
                services.AddSingleton<IProductVersionProvider, PSVersionProvider>();
            });
            _serviceProviderHost.Initialize(
                new ClientMetadata(ClientType.PowerShell, FirstPartyApplicationId));
        }

        ImportTelemetry.EmitInBackground(timeline, importKind, clock.GetUtcNow().UtcDateTime);
    }

    public void OnRemove(PSModuleInfo module)
    {
        _serviceProviderHost.Dispose();
    }

}
