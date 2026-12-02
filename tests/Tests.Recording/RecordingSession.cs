// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Tests.Recording;

/// <summary>
/// Ties a scenario's mode, recording file, and interceptors together. Playback loads the committed
/// recording (each <see cref="CreateInterceptor"/> replays it independently, so one recording drives
/// both surfaces) and <see cref="Save"/> is a no-op. Record captures against the live pipeline and
/// <see cref="Save"/> writes the file. Capture from a single surface. Live executes without capture
/// or recording file I/O, even when a recording already exists.
/// </summary>
public sealed class RecordingSession
{
    private readonly IRequestMatcher? _matcher;
    private readonly RecordingSanitizers? _sanitizers;

    private RecordingSession(RecorderMode mode, string path, SessionRecord record, IRequestMatcher? matcher, RecordingSanitizers? sanitizers)
    {
        Mode = mode;
        Path = path;
        Record = record;
        _matcher = matcher;
        _sanitizers = sanitizers;
    }

    public RecorderMode Mode { get; }

    public bool UsesLiveServices => Mode.UsesLiveServices();

    /// <summary>The recording file read in Playback, written in Record, and ignored in Live.</summary>
    public string Path { get; }

    /// <summary>The recording: loaded in Playback, accumulated in Record, empty in Live.</summary>
    public SessionRecord Record { get; }

    /// <summary>Opens the session with an explicit mode and file. Tests use the canonical layout helper in SessionRecordFiles.</summary>
    public static RecordingSession Open(RecorderMode mode, string path, IRequestMatcher? matcher = null, RecordingSanitizers? sanitizers = null)
    {
        // Live must not inspect an existing recording (which may be absent or invalid).
        var record = mode == RecorderMode.Playback ? SessionRecord.Load(path) : new SessionRecord();
        return new RecordingSession(mode, path, record, matcher, sanitizers);
    }

    /// <summary>
    /// A fresh interceptor over this session's recording. In playback each interceptor tracks its own
    /// consumption, so one per surface replays the whole recording; in record they share the one
    /// growing recording.
    /// </summary>
    public RecordPlaybackInterceptor CreateInterceptor()
        => new(Mode, Record, _matcher, _sanitizers);

    /// <summary>Writes only in Record. Playback and Live never create or modify recording files.</summary>
    public void Save()
    {
        if (Mode == RecorderMode.Record)
        {
            Record.Save(Path);
        }
    }
}
