// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net.Sockets;

namespace Core.Telemetry;

/// <summary>
/// The local OTLP collector that a local-mode process sends its telemetry to directly. The port is
/// checked before exporting, so a stopped collector costs one short connection attempt instead of
/// exporter retries when the process exits.
/// </summary>
internal sealed class LocalCollector
{
    /// <summary>
    /// How long the port check waits before treating the collector as stopped. Windows retries a
    /// refused localhost connection for about 2 s before failing it, so the check can't wait for
    /// the refusal; a running collector accepts in a few milliseconds.
    /// </summary>
    internal static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(50);

    private readonly Func<Uri, bool> _isListening;
    private readonly Action<string> _reportDebug;

    internal LocalCollector(Uri endpoint, Func<Uri, bool> isListening, Action<string> reportDebug)
    {
        Endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _isListening = isListening ?? throw new ArgumentNullException(nameof(isListening));
        _reportDebug = reportDebug ?? throw new ArgumentNullException(nameof(reportDebug));
    }

    internal Uri Endpoint { get; }

    /// <summary>The configured collector (<c>AZCLIPS_OTLP_PORT</c>), checked with <see cref="ProbeTimeout"/>.</summary>
    internal static LocalCollector Create(Action<string> reportDebug) =>
        new(LocalOtlpEndpointResolver.Resolve(), endpoint => IsListening(endpoint, ProbeTimeout), reportDebug);

    /// <summary>
    /// Checks the collector's port. When nothing answers, reports that this command's telemetry was
    /// dropped and returns false.
    /// </summary>
    internal bool TryReach()
    {
        if (_isListening(Endpoint))
            return true;
        ReportDebug($"Local telemetry collector isn't reachable at {Endpoint.Authority}; telemetry from this command was dropped.");
        return false;
    }

    internal void ReportDebug(string message)
    {
        try
        {
            _reportDebug(message);
        }
        catch
        {
            // A diagnostic must never fail the command.
        }
    }

    internal static bool IsListening(Uri endpoint, TimeSpan timeout)
    {
        try
        {
            using var client = new TcpClient();
            using var cancellation = new CancellationTokenSource(timeout);
            client.ConnectAsync(endpoint.DnsSafeHost, endpoint.Port, cancellation.Token)
                .AsTask().GetAwaiter().GetResult();
            return true;
        }
        catch
        {
            // Any failure means the collector can't be used; the probe must never fail the command.
            return false;
        }
    }
}
