// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Management.Automation;
using Core.Abstractions;
using Core.DependencyInjection;
using Core.Runtime;
using Core.Telemetry.Export;
using Core.Telemetry.Instrumentation;
using Microsoft.Azure.Azclips.Cmdlets.Accounts.Telemetry;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Azure.Azclips.Cmdlets.Accounts;

public class ModuleInitializer : IModuleAssemblyInitializer, IModuleAssemblyCleanup
{
    private const string FirstPartyApplicationId = "1950a258-227b-4e31-a9cf-717495945fc2";

    public void OnImport()
    {
        var clock = TimeProvider.System;
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, clock);
        var importKind = ImportTelemetry.NextImportKind();

        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
            AzclipsServiceProvider.PrependRegistration(services =>
                services.AddSingleton<ITelemetrySender, DirectTelemetrySender>());

            AzclipsServiceProvider.OverrideRegistration(services =>
            {
                services.AddSingleton<IArgumentParsingProvider, PSArgumentParsingProvider>();
                services.AddSingleton<ITelemetryProvider, PSTelemetryProvider>();
                services.AddSingleton<IProductVersionProvider, PSVersionProvider>();
                services.AddSingleton<IUserAgentProvider>(sp =>
                {
                    var version = sp.GetRequiredService<IProductVersionProvider>().ProductVersion;
                    ArgumentNullException.ThrowIfNull(version);
                    return new UserAgentProvider($"AzurePowershell/{version} {UserAgentProvider.PreviewProduct}");
                });
            });
            AzclipsServiceProvider.Initialize(
                new ClientMetadata(ClientType.PowerShell, FirstPartyApplicationId));
        }

        ImportTelemetry.EmitInBackground(timeline, importKind, clock.GetUtcNow().UtcDateTime);
    }

    public void OnRemove(PSModuleInfo module)
    {
        AzclipsServiceProvider.Dispose();
    }

}
