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
    private static readonly TimeSpan ImportTelemetryGracePeriod = TimeSpan.FromSeconds(2);
    private static readonly object LifecycleGate = new();
    private static ImportTelemetry.PendingEmits? _pendingEmits;
    private static bool _exiting;

    static ModuleInitializer()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (LifecycleGate)
            {
                _exiting = true;
                DrainImportTelemetry();
            }
        };
    }

    public void OnImport()
    {
        var clock = TimeProvider.System;
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, clock);
        var importKind = ImportTelemetry.NextImportKind();

        lock (LifecycleGate)
        {
            if (_exiting)
            {
                return;
            }

            using (timeline.Measure(ImportTelemetry.ContainerSpanName))
            {
                AzclipsServiceProvider.PrependRegistration(services =>
                    services.AddSingleton<ITelemetrySender, DirectTelemetrySender>());

                AzclipsServiceProvider.OverrideRegistration(services =>
                {
                    services.AddSingleton<IArgumentParsingProvider, PSArgumentParsingProvider>();
                    services.AddSingleton<ITelemetryProvider, PSTelemetryProvider>();
                    services.AddSingleton<IUserAgentHandler, PSUserAgentHandler>();
                    services.AddSingleton<IProductVersionProvider, PSVersionProvider>();
                });
                AzclipsServiceProvider.Initialize(
                    new ClientMetadata(ClientType.PowerShell, FirstPartyApplicationId));
            }

            _pendingEmits ??= new();
            ImportTelemetry.EmitInBackground(_pendingEmits, timeline, importKind, clock.GetUtcNow().UtcDateTime);
        }
    }

    public void OnRemove(PSModuleInfo module)
    {
        lock (LifecycleGate)
        {
            DrainImportTelemetry();
            AzclipsServiceProvider.Dispose();
        }
    }

    private static void DrainImportTelemetry()
    {
        _pendingEmits?.Drain(ImportTelemetryGracePeriod);
        _pendingEmits = null;
    }
}
