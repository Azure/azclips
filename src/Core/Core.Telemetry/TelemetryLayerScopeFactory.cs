// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Core.Telemetry;

/// <summary>Creates isolated layer pipelines without replacing a host's default telemetry registration.</summary>
public sealed class TelemetryLayerScopeFactory : ITelemetryLayerScopeFactory
{
    private static readonly object SourcesGate = new();
    private static readonly Dictionary<string, object> LiveSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly ITraceDirectoryProvider _traceDirectory;
    private readonly IConfigurationService _configuration;
    private readonly TelemetryLayerCatalog _catalog;
    private readonly TelemetryLayerScopeOptions _options;
    private readonly IAssemblyLoadingService _assemblyLoadingService;

    public TelemetryLayerScopeFactory(
        ITraceDirectoryProvider traceDirectory,
        IConfigurationService configuration,
        IAssemblyLoadingService assemblyLoadingService,
        TelemetryLayerCatalog? catalog = null,
        TimeProvider? timeProvider = null,
        ILoggingService? logging = null)
        : this(traceDirectory, configuration, assemblyLoadingService, catalog,
            CreateOptions(timeProvider ?? TimeProvider.System, catalog ?? new TelemetryLayerCatalog(),
                TelemetryTargetResolver.BypassesRules, message => logging?.Debug(message)))
    {
    }

    /// <summary>
    /// The default options. In local mode, layer records stay in memory and are replayed to the
    /// local collector when the scope publishes, so no layer file is written.
    /// </summary>
    internal static TelemetryLayerScopeOptions CreateOptions(
        TimeProvider timeProvider, TelemetryLayerCatalog catalog, bool bypassRules, Action<string> reportDebug) =>
        new()
        {
            TimeProvider = timeProvider,
            FileSystem = bypassRules
                ? new LocalCollectorLayerFileSystem(
                    catalog.Layers, LocalCollector.Create(reportDebug),
                    new TracerProviderExportSink([TelemetryTarget.Local]))
                : new LayerTraceFileSystem(),
        };

    internal TelemetryLayerScopeFactory(
        ITraceDirectoryProvider traceDirectory,
        IConfigurationService configuration,
        IAssemblyLoadingService assemblyLoadingService,
        TelemetryLayerCatalog? catalog,
        TelemetryLayerScopeOptions options)
    {
        _traceDirectory = traceDirectory ?? throw new ArgumentNullException(nameof(traceDirectory));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _catalog = catalog ?? new TelemetryLayerCatalog();
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _assemblyLoadingService = assemblyLoadingService ?? throw new ArgumentNullException(nameof(assemblyLoadingService));
    }

    public LayerTelemetryScope CreateScope(
        string layer,
        TelemetryInvocationContext context,
        string? fileId = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var descriptor = _catalog.Get(layer);
        LayerTraceFileSession.ValidateId(context.InvocationId, nameof(context.InvocationId));
        var id = fileId ?? Guid.NewGuid().ToString("N");
        LayerTraceFileSession.ValidateId(id, nameof(fileId));
        var enabled = context.Enabled && _configuration.GetConfiguration<TelemetryOptions>().Enabled;
        object? owner = null;
        if (enabled)
        {
            lock (SourcesGate)
            {
                if (!LiveSources.ContainsKey(descriptor.SourceName))
                {
                    owner = new object();
                    LiveSources.Add(descriptor.SourceName, owner);
                }
            }
        }

        return new LayerTelemetryScope(
            descriptor, context, id, _traceDirectory, _configuration, _options,
            disabled: !enabled, unavailable: enabled && owner is null,
            releaseSource: owner is null ? null : () => Release(descriptor.SourceName, owner),
            productVersion: _assemblyLoadingService.GetProductVersion());
    }

    ITelemetryLayerScope ITelemetryLayerScopeFactory.CreateScope(
        string layer, TelemetryInvocationContext context, string? fileId) =>
        CreateScope(layer, context, fileId);

    private static void Release(string source, object owner)
    {
        lock (SourcesGate)
        {
            if (LiveSources.TryGetValue(source, out var registered) && ReferenceEquals(registered, owner))
                LiveSources.Remove(source);
        }
    }
}
