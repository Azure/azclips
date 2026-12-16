using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;
using Core.DependencyInjection;
using Core.Runtime.Handler;
using Tests.Common.Recording;
using Tests.Recording;

namespace Scenario.Tests;

/// <summary>Offline tests of Live's no-capture/no-recording-I/O contract. Never acquires a token or calls Azure.</summary>
[Collection("Scenario Tests")]
public class LiveModeTests
{
    [Fact]
    public void Session_Live_DoesNotCreateRecordingOrParentDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "azclips-live-tests-" + Guid.NewGuid().ToString("N"));
        var session = RecordingSession.Open(RecorderMode.Live, Path.Combine(directory, "recording.json"));

        Assert.True(session.UsesLiveServices);
        Assert.Empty(session.Record.Entries);
        Assert.Equal(RecorderMode.Live, session.CreateInterceptor().Mode);
        session.Save();
        session.Save();

        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void Session_Live_IgnoresLockedInvalidRecording_AndNeverRewritesIt()
    {
        var directory = Directory.CreateTempSubdirectory("azclips-live-tests-").FullName;
        var path = Path.Combine(directory, "recording.json");
        const string invalidJson = "not a recording: { invalid JSON";
        try
        {
            File.WriteAllText(path, invalidJson);
            var before = File.GetLastWriteTimeUtc(path);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var session = RecordingSession.Open(RecorderMode.Live, path);
                Assert.Empty(session.Record.Entries);
                // Even a caller mutating the exposed in-memory record must not cause Save to persist it.
                session.Record.Metadata["scenario"] = "offline-live-test";
                session.Save();
            }

            Assert.Equal(invalidJson, File.ReadAllText(path));
            Assert.Equal(before, File.GetLastWriteTimeUtc(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void OpenSession_Live_StampsScenarioMetadataWithoutCreatingRecording()
    {
        var original = Environment.GetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, "Live");
            var session = SessionRecordFiles.OpenSession(typeof(LiveModeTests), nameof(OpenSession_Live_StampsScenarioMetadataWithoutCreatingRecording));

            Assert.Equal(RecorderMode.Live, session.Mode);
            Assert.Equal($"{nameof(LiveModeTests)}/{nameof(OpenSession_Live_StampsScenarioMetadataWithoutCreatingRecording)}", session.Record.Metadata["scenario"]);
            session.Save();
            Assert.False(File.Exists(session.Path));
        }
        finally
        {
            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, original);
        }
    }

    [Fact]
    public async Task Interceptor_Live_ForwardsUnchangedWithoutReadingBodiesOrInvokingRecordingCallbacks()
    {
        var record = new SessionRecord();
        var interceptor = new RecordPlaybackInterceptor(
            RecorderMode.Live, record,
            matcher: new UnusedMatcher(),
            sanitizers: new RecordingSanitizers([new UnusedSanitizer()], []),
            alreadyConsumed: UnusedConsumptionSeed(),
            onConsumed: _ => throw new InvalidOperationException("Live must not consume entries."),
            onRecorded: _ => throw new InvalidOperationException("Live must not call the save callback."));
        using var requestBody = new UnreadableContent();
        using var responseBody = new UnreadableContent();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.invalid/live") { Content = requestBody };
        // A synthetic token: the interceptor must preserve auth supplied by the real upstream auth step.
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "offline-test-token");
        using var expected = new HttpResponseMessage(HttpStatusCode.Accepted) { Content = responseBody };
        expected.Headers.TryAddWithoutValidation("Retry-After", "17");
        var next = new DelegateNext((sent, callback) =>
        {
            Assert.Same(request, sent);
            Assert.Null(callback);
            Assert.Same(requestBody, sent.Content);
            Assert.Equal("offline-test-token", sent.Headers.Authorization?.Parameter);
            return Task.FromResult(expected);
        });

        var actual = await interceptor.SendAsync(request, null!, next);

        Assert.Same(expected, actual);
        Assert.Same(responseBody, actual.Content);
        Assert.Equal("17", Assert.Single(actual.Headers.GetValues("Retry-After")));
        Assert.Equal(0, requestBody.ReadAttempts);
        Assert.Equal(0, responseBody.ReadAttempts);
        Assert.Empty(interceptor.Sent);
        Assert.Empty(record.Entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interceptor_Live_PropagatesFailureOrCancellationWithoutCapture(bool canceled)
    {
        var session = RecordingSession.Open(RecorderMode.Live, "unused-recording-path");
        var interceptor = session.CreateInterceptor();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.invalid/live");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = new HttpRequestException("Synthetic backend failure.");
        var next = new DelegateNext((_, _) => canceled
            ? Task.FromCanceled<HttpResponseMessage>(cancellation.Token)
            : Task.FromException<HttpResponseMessage>(error));

        if (canceled)
        {
            var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interceptor.SendAsync(request, null!, next));
            Assert.Equal(cancellation.Token, thrown.CancellationToken);
        }
        else
        {
            Assert.Same(error, await Assert.ThrowsAsync<HttpRequestException>(() => interceptor.SendAsync(request, null!, next)));
        }
        Assert.Empty(interceptor.Sent);
        Assert.Empty(session.Record.Entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hook_Live_LeavesRealAuthAndHttpRegistrationsUntouched_WithoutRecordingOrLedgerIO(bool existing)
    {
        var directory = Path.Combine(Path.GetTempPath(), "azclips-live-hook-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "recording.json");
        var originalMode = Environment.GetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable);
        var originalPath = Environment.GetEnvironmentVariable(RecordingHook.RecordingPathVariable);
        try
        {
            if (existing)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(path, "invalid recording");
                File.WriteAllText(path + ".consumed", "invalid ledger");
            }
            using (var recordingLock = existing ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None) : null)
            using (var ledgerLock = existing ? new FileStream(path + ".consumed", FileMode.Open, FileAccess.Read, FileShare.None) : null)
            {
                Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, "Live");
                Environment.SetEnvironmentVariable(RecordingHook.RecordingPathVariable, path);
                AzclipsServiceProvider.Dispose();

                RecordingHook.TryRegister();

                // Inspect descriptors only: never instantiate auth/profile services, inspect profiles, or request a token.
                bool checkedRegistrations = false;
                AzclipsServiceProvider.OverrideRegistration(services =>
                {
                    Assert.Equal("MsalAuthService", services.Last(service => service.ServiceType == typeof(IAuthService)).ImplementationType?.Name);
                    Assert.Equal(typeof(DefaultHttpTerminateHandler), services.Last(service => service.ServiceType == typeof(IHttpTerminateHandler)).ImplementationType);
                    Assert.DoesNotContain(services, service => !service.IsKeyedService && service.ImplementationInstance is RecordPlaybackInterceptor);
                    checkedRegistrations = true;
                });
                AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
                Assert.True(checkedRegistrations);
                // A no-op hook is also safe after initialization (any attempt to override DI would throw).
                RecordingHook.TryRegister();
            }

            if (existing)
            {
                Assert.Equal("invalid recording", File.ReadAllText(path));
                Assert.Equal("invalid ledger", File.ReadAllText(path + ".consumed"));
                Assert.Equal(2, Directory.GetFiles(directory).Length);
            }
            else
            {
                Assert.False(Directory.Exists(directory));
            }
        }
        finally
        {
            AzclipsServiceProvider.Dispose();
            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, originalMode);
            Environment.SetEnvironmentVariable(RecordingHook.RecordingPathVariable, originalPath);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ScriptEnvironment_Live_InheritsRealHomeAndAuth_WithoutRecordingHookOrFiles()
    {
        var psi = new ProcessStartInfo();
        psi.Environment.Clear();
        psi.Environment["AZCLIPS_HOME"] = "existing-live-home";
        psi.Environment["AZURE_CLIENT_ID"] = "synthetic-client";
        psi.Environment[RecordingHook.RecordingPathVariable] = "must-not-open.json";

        ScriptScenarioRunner.ConfigureRecordingEnvironment(psi, RecorderMode.Live);

        Assert.Equal("existing-live-home", psi.Environment["AZCLIPS_HOME"]);
        Assert.Equal("synthetic-client", psi.Environment["AZURE_CLIENT_ID"]);
        Assert.Equal("Live", psi.Environment[RecorderModeResolver.EnvironmentVariable]);
        Assert.False(psi.Environment.ContainsKey(RecordingHook.RecordingPathVariable));
        Assert.False(psi.Environment.ContainsKey("DOTNET_STARTUP_HOOKS"));
        Assert.Equal(3, psi.Environment.Count);
    }

    private sealed class DelegateNext(Func<HttpRequestMessage, IEventPublisher, Task<HttpResponseMessage>> send) : ISendAsync
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, IEventPublisher callback) => send(request, callback);
    }

    private sealed class UnreadableContent : HttpContent
    {
        public int ReadAttempts { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            ReadAttempts++;
            throw new InvalidOperationException("Live must not buffer HTTP content.");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class UnusedMatcher : IRequestMatcher
    {
        public string Description => throw new InvalidOperationException("Live must not use a matcher.");
        public bool Matches(RecordedRequest recorded, CapturedHttpRequest outgoing)
            => throw new InvalidOperationException("Live must not match recordings.");
    }

    private sealed class UnusedSanitizer : IRecordingSanitizer
    {
        public string Name => "unused";
        public string Sanitize(string value) => throw new InvalidOperationException("Live must not sanitize traffic.");
    }

    private static IEnumerable<int> UnusedConsumptionSeed()
        => Enumerable.Range(0, 1).Select<int, int>(_ => throw new InvalidOperationException("Live must not read consumption state."));
}