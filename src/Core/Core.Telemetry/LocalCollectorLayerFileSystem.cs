// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text;

namespace Core.Telemetry;

/// <summary>
/// Local mode's layer storage. Records stay in memory, and publishing a layer "file" replays them
/// to the local collector in this process instead of handing a file to the uploader. Nothing is
/// written to disk.
/// </summary>
/// <remarks>
/// Replaying the finished records, rather than exporting live spans, keeps details that exist only
/// in the records, such as terminal outcome tags. Replay works as the uploader's does: spans get
/// new IDs but keep their trace ID and any parent outside the layer.
/// </remarks>
internal sealed class LocalCollectorLayerFileSystem : ILayerTraceFileSystem
{
    private readonly object _gate = new();
    private readonly Dictionary<string, byte[]> _contents = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, TelemetryLayer> _layers;
    private readonly LocalCollector _collector;
    private readonly ITraceExportSink _sink;

    internal LocalCollectorLayerFileSystem(
        IEnumerable<TelemetryLayer> layers, LocalCollector collector, ITraceExportSink sink)
    {
        ArgumentNullException.ThrowIfNull(layers);
        _layers = layers.ToDictionary(layer => layer.FileToken, StringComparer.Ordinal);
        _collector = collector ?? throw new ArgumentNullException(nameof(collector));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    public void CreateDirectory(string path)
    {
    }

    public Stream OpenWrite(string path, bool createNew)
    {
        lock (_gate)
        {
            var exists = _contents.TryGetValue(path, out var content);
            if (createNew && exists)
                throw new IOException("The layer buffer already exists.");
            if (!createNew && !exists)
                throw new FileNotFoundException("The layer buffer doesn't exist.", path);

            var stream = new BufferStream(path);
            if (content is not null)
                stream.Write(content);
            if (createNew)
                _contents[path] = [];
            return stream;
        }
    }

    // Flushing commits the stream's bytes, as a file flush makes them durable. The session flushes
    // after every write and after every rollback, then disposes the stream.
    public void Flush(Stream stream)
    {
        var buffer = (BufferStream)stream;
        lock (_gate)
            _contents[buffer.Path] = buffer.ToArray();
    }

    public void Move(string source, string destination)
    {
        byte[]? content;
        lock (_gate)
        {
            if (!_contents.Remove(source, out content))
                throw new FileNotFoundException("The layer buffer doesn't exist.", source);
        }

        // Publication always succeeds here. A dropped export is reported, not retried, so the
        // session never prints a rename_failed diagnostic.
        if (!TraceFileStore.TryGetLayerToken(destination, out var token) ||
            !_layers.TryGetValue(token, out var layer) ||
            !TraceUploader.TryReadLayerEntries(Encoding.UTF8.GetString(content), layer, out var entries))
        {
            _collector.ReportDebug("Local layer telemetry records were invalid and were dropped.");
            return;
        }
        if (!_collector.TryReach())
            return;
        try
        {
            if (!_sink.TryExport(layer.ServiceName, entries, entries[0].GetUploadRegion(),
                    TraceReplayProfile.ManagedLayer, new TraceReplayContext()))
                _collector.ReportDebug($"The local telemetry collector didn't confirm {layer.ServiceName} telemetry; some spans may be missing.");
        }
        catch
        {
            _collector.ReportDebug($"Local {layer.ServiceName} telemetry couldn't be exported; it was dropped.");
        }
    }

    private sealed class BufferStream(string path) : MemoryStream
    {
        internal string Path { get; } = path;
    }
}
