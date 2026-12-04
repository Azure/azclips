// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;

namespace Core.Telemetry;

public static class DIRegisterExtensions
{
    /// <summary>
    /// Extension method to register telemetry-related services.
    /// </summary>
    public static IServiceCollection RegisterTelemetryServices(this IServiceCollection services) =>
        services.RegisterTelemetryServices(TelemetryTargetResolver.BypassesRules);

    internal static IServiceCollection RegisterTelemetryServices(this IServiceCollection services, bool bypassRules)
    {
        services.AddSingleton<ITelemetryProvider, DefaultTelemetryProvider>();
        services.AddSingleton<ITelemetryService, TelemetryService>();
        services.AddSingleton<ITraceDirectoryProvider, DefaultTraceDirectoryProvider>();
        services.AddSingleton<TelemetryUploadReservation>();
        services.AddSingleton<TelemetryUpload>();
        services.AddSingleton<DataBoundaryResolver>();
        services.AddSingleton<ITelemetryPropertyFilter, DefaultTelemetryPropertyFilter>();
        services.AddSingleton<ITelemetryActivityNameFilter, DefaultTelemetryActivityNameFilter>();
        // With the rules bypassed, the local collector is this process's only destination.
        if (!bypassRules)
        {
            services.AddSingleton<BaseProcessor<Activity>, DefaultActivityNameFilterProcessor>();
            services.AddSingleton<BaseProcessor<Activity>, DefaultTelemetryPropertyFilterProcessor>();
        }
        return services;
    }

    /// <summary>
    /// Registers the CLI and TUI telemetry sender: trace files for the detached uploader, or in
    /// local mode, direct export to the local collector with nothing written to disk.
    /// </summary>
    public static IServiceCollection AddClientTelemetrySender(this IServiceCollection services) =>
        services.AddClientTelemetrySender(TelemetryTargetResolver.BypassesRules);

    internal static IServiceCollection AddClientTelemetrySender(
        this IServiceCollection services, bool bypassRules, LocalCollector? localCollector = null)
    {
        if (!bypassRules)
            return services.AddSingleton<ITelemetrySender, FileTelemetrySender>();

        return services.AddSingleton<ITelemetrySender>(provider => new DirectTelemetrySender(
            localCollector ?? LocalCollector.Create(
                message => provider.GetRequiredService<ILoggingService>().Debug(message)),
            provider.GetRequiredService<ClientMetadata>().ClientType.ToString()));
    }
}
