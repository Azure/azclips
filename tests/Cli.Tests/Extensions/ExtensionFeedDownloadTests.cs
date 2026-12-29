// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Net.Sockets;
using System.Text;
using Core.Abstractions;
using Core.Configuration.Options;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Extensions.Extension;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NuGet.Packaging;
using NuGet.Versioning;
using Tests.Common.Stubs;

namespace Cli.Tests;

[Collection("Azclips Service Provider Tests")]
public sealed class ExtensionFeedDownloadTests : IDisposable
{
    private const string PackageId = "azclips.tests.download";
    private const string Version = "1.0.0";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "azclips-feedtest-" + Guid.NewGuid().ToString("N"));
    private readonly string? _originalPackages = Environment.GetEnvironmentVariable("NUGET_PACKAGES");

    public ExtensionFeedDownloadTests()
    {
        Environment.SetEnvironmentVariable("NUGET_PACKAGES", GlobalPackages);
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.GetConfiguration<AssemblyLoadingOptions>())
            .Returns(new AssemblyLoadingOptions { InstalledExtensionsRoot = Path.Combine(_root, "installed") });
        AzclipsServiceProvider.Dispose();
        AzclipsServiceProvider.OverrideRegistration(services => services.AddSingleton(config.Object));
        AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
    }

    private string GlobalPackages => Path.Combine(_root, "global-packages");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("NUGET_PACKAGES", _originalPackages);
        AzclipsServiceProvider.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public async Task HttpFeedInstall_LeavesNoGlobalPackagesEntryOrTemporaryFiles()
    {
        using var feed = new FakeFeed(CreatePackage());
        var before = DownloadDirectories();

        using var installation = await Installer(feed.Url).PrepareExtensionAsync(PackageId, Version);

        Assert.Equal("feed", File.ReadAllText(Path.Combine(installation.ContentPath, "Fake.dll")));
        Assert.False(Directory.Exists(GlobalPackages));
        Assert.Equal(before, DownloadDirectories());
    }

    [Fact]
    public async Task CachedGlobalPackage_IsNotUsed()
    {
        var cached = Path.Combine(GlobalPackages, PackageId, Version);
        Directory.CreateDirectory(Path.Combine(cached, "lib", "net10.0"));
        File.WriteAllText(Path.Combine(cached, "lib", "net10.0", "Fake.dll"), "cache");
        var emptyFeed = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;

        var error = await Assert.ThrowsAsync<AzclipsErrorException>(() =>
            Installer(emptyFeed).PrepareExtensionAsync(PackageId, Version));

        Assert.Equal("ExtensionNotFound", error.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledDownload_LeavesNoTemporaryFiles(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        using var feed = new FakeFeed(cancel ? CreatePackage() : Encoding.UTF8.GetBytes("not a package"),
            onPackageRequest: cancel ? cancellation.Cancel : null);
        var before = DownloadDirectories();

        var error = await Record.ExceptionAsync(() =>
            Installer(feed.Url).PrepareExtensionAsync(PackageId, Version, cancellation.Token));

        Assert.NotNull(error);
        if (cancel)
        {
            Assert.IsAssignableFrom<OperationCanceledException>(error);
        }
        Assert.Equal(before, DownloadDirectories());
        Assert.False(Directory.Exists(GlobalPackages));
        var staging = Path.Combine(_root, "installed", ".staging");
        Assert.True(!Directory.Exists(staging) || !Directory.EnumerateFileSystemEntries(staging).Any());
    }

    private static ExtensionInstaller Installer(string feedUrl) => new(new NullLoggingService(), feedUrl);

    private static string[] DownloadDirectories() =>
        Directory.GetDirectories(Path.GetTempPath(), "azclips-download-*").Order().ToArray();

    private byte[] CreatePackage()
    {
        Directory.CreateDirectory(_root);
        var payload = Path.Combine(_root, "payload.dll");
        File.WriteAllText(payload, "feed");
        var builder = new PackageBuilder { Id = PackageId, Version = NuGetVersion.Parse(Version), Description = "Download fixture" };
        builder.Authors.Add("Tests");
        builder.Files.Add(new PhysicalPackageFile { SourcePath = payload, TargetPath = "lib/net10.0/Fake.dll" });
        using var stream = new MemoryStream();
        builder.Save(stream);
        return stream.ToArray();
    }

    private sealed class FakeFeed : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly string _base;

        public FakeFeed(byte[] package, Action? onPackageRequest = null)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            _base = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            probe.Stop();
            _listener.Prefixes.Add(_base);
            _listener.Start();
            _ = ServeAsync(package, onPackageRequest);
        }

        public string Url => _base + "index.json";

        private async Task ServeAsync(byte[] package, Action? onPackageRequest)
        {
            while (_listener.IsListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    var path = context.Request.Url!.AbsolutePath;
                    byte[]? body = null;
                    if (path == "/index.json")
                    {
                        body = Encoding.UTF8.GetBytes(
                            $$"""{"version":"3.0.0","resources":[{"@id":"{{_base}}flat/","@type":"PackageBaseAddress/3.0.0"},{"@id":"{{_base}}reg/","@type":"RegistrationsBaseUrl/3.6.0"}]}""");
                    }
                    else if (path == $"/flat/{PackageId}/index.json")
                    {
                        body = Encoding.UTF8.GetBytes($$"""{"versions":["{{Version}}"]}""");
                    }
                    else if (path == $"/flat/{PackageId}/{Version}/{PackageId}.{Version}.nupkg")
                    {
                        onPackageRequest?.Invoke();
                        body = package;
                    }

                    context.Response.StatusCode = body is null ? 404 : 200;
                    if (body is not null)
                    {
                        await context.Response.OutputStream.WriteAsync(body);
                    }
                    context.Response.Close();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                }
            }
        }

        public void Dispose() => _listener.Close();
    }
}
