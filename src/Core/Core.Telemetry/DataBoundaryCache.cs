// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Core.Abstractions;

namespace Core.Telemetry;

/// <summary>
/// File-backed tenant cache that stores confirmed EU/Global boundaries, never fallback destinations.
/// </summary>
/// <remarks>
/// Memory entries belong to this store instance and cannot leak into another storage root.
/// An entry stored with a lifetime keeps its expiry in the value (<c>EU|2026-12-18T10:00:00.0000000+00:00</c>),
/// so the file stays a plain string map that older versions still read; they never look up such keys.
/// </remarks>
internal sealed class DataBoundaryCache(IPersistenceStore persistence, TimeProvider? timeProvider = null)
{
    private const char ExpirySeparator = '|';

    /// <summary>An already expired value: a cache miss that never falls back to the file.</summary>
    private static readonly string RemovedMarker =
        $"{ExpirySeparator}{DateTimeOffset.MinValue.ToString("O", CultureInfo.InvariantCulture)}";

    private readonly ConcurrentDictionary<string, string> _memoryCache = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    /// <summary>
    /// Returns the cached value, or null when there is none or it has expired; the resolver validates
    /// values from legacy cache files.
    /// </summary>
    internal async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_memoryCache.TryGetValue(key, out var memoryValue))
            return Unexpired(key, memoryValue);

        try
        {
            var content = await persistence.ReadAsync(HomePaths.DataBoundaryCacheFileName, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (content is null)
                return null;

            var cache = Deserialize(content);
            if (cache is not null && cache.TryGetValue(key, out var value))
            {
                _memoryCache[key] = value;
                return Unexpired(key, value);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportFailure("read", ex);
        }

        return null;
    }

    /// <summary>
    /// Stores (or updates) the data boundary for <paramref name="key"/>, valid for <paramref name="lifetime"/>
    /// when one is given. Expired entries are dropped from the file on every write.
    /// </summary>
    internal async Task SetAsync(string key, string dataBoundary, TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!DataBoundaryRouting.IsConfirmed(dataBoundary))
            throw new ArgumentException("Only confirmed EU or Global boundaries can be cached.", nameof(dataBoundary));

        dataBoundary = DataBoundaryRouting.Normalize(dataBoundary);
        var value = lifetime is { } validFor
            ? $"{dataBoundary}{ExpirySeparator}{(_time.GetUtcNow() + validFor).ToString("O", CultureInfo.InvariantCulture)}"
            : dataBoundary;
        await UpdateFileAsync(cache => cache[key] = value, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        _memoryCache[key] = value;
    }

    /// <summary>Removes the entry for <paramref name="key"/>, if there is one; the file is only rewritten then.</summary>
    internal async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Keep a miss in memory even if the file cannot be rewritten, so this process never reads the
        // removed value back from disk; SetAsync replaces the marker once a fresh boundary is confirmed.
        _memoryCache[key] = RemovedMarker;
        try
        {
            var content = await persistence.ReadAsync(HomePaths.DataBoundaryCacheFileName, cancellationToken).ConfigureAwait(false);
            if (content is null || !Deserialize(content).ContainsKey(key))
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportFailure("read", ex);
            return;
        }

        await UpdateFileAsync(cache => cache.Remove(key), cancellationToken).ConfigureAwait(false);
    }

    private async Task UpdateFileAsync(Action<Dictionary<string, string>> update, CancellationToken cancellationToken)
    {
        try
        {
            await persistence.EnsureDirectoryAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            using var cacheLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
            var content = await persistence.ReadAsync(HomePaths.DataBoundaryCacheFileName, cancellationToken).ConfigureAwait(false);
            var cache = content is null
                ? new Dictionary<string, string>()
                : Deserialize(content);

            foreach (var expired in cache.Where(e => IsExpired(e.Key, e.Value)).Select(e => e.Key).ToList())
                cache.Remove(expired);
            update(cache);

            await persistence.WriteAsync(HomePaths.DataBoundaryCacheFileName,
                JsonSerializer.SerializeToUtf8Bytes(cache, JsonOptions), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportFailure("write", ex);
        }
    }

    /// <summary>Returns the boundary part of a value, or null when the value has expired.</summary>
    private string? Unexpired(string key, string value)
    {
        if (IsExpired(key, value))
            return null;

        var separator = value.IndexOf(ExpirySeparator);
        return separator < 0 ? value : value[..separator];
    }

    /// <summary>
    /// True for a value with an expiry that has passed or cannot be read, and for a value without an
    /// expiry under a key that requires one.
    /// </summary>
    private bool IsExpired(string key, string value)
    {
        var separator = value.IndexOf(ExpirySeparator);
        if (separator < 0)
            return DataBoundaryKey.RequiresExpiry(key);

        return !DateTimeOffset.TryParse(value[(separator + 1)..], CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var expiresAt)
            || expiresAt <= _time.GetUtcNow();
    }

    private async Task<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        var lockPath = persistence.GetFilePath(HomePaths.DataBoundaryCacheFileName + ".lock");
        var deadline = DateTime.UtcNow.AddSeconds(2);

        while (true)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

        }
    }

    private static void ReportFailure(string operation, Exception exception) =>
        Console.Error.WriteLine($"[{nameof(DataBoundaryCache)}] Cache {operation} failed: {exception.GetType().Name}.");

    private static Dictionary<string, string> Deserialize(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content));
        return JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd()) ?? new();
    }
}
