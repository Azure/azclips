// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using Core.Abstractions;
using Core.Runtime.Persistence;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Core.Telemetry.Tests;

public class TelemetrySenderRegistrationTests
{
    [Fact]
    public void RegisterTelemetryServices_ShouldRegisterNoTelemetrySender_SoHostsPickTheirOwn()
    {
        // ModuleInitializer registers DirectTelemetrySender in the PREPEND phase, which runs
        // before these defaults. A default sender here would clobber it and silently disable
        // PowerShell's telemetry export.
        var services = new ServiceCollection();
        services.RegisterTelemetryServices();

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(ITelemetrySender));
    }

    [Fact]
    public void RegisterTelemetryServices_SkipsFilterProcessors_OnlyWhenRulesAreBypassed()
    {
        var filtered = new ServiceCollection().RegisterTelemetryServices(bypassRules: false);
        var bypassed = new ServiceCollection().RegisterTelemetryServices(bypassRules: true);

        Assert.Equal(
            new[] { typeof(DefaultActivityNameFilterProcessor), typeof(DefaultTelemetryPropertyFilterProcessor) },
            filtered.Where(IsActivityProcessor).Select(descriptor => descriptor.ImplementationType!).ToArray());
        Assert.DoesNotContain(bypassed, IsActivityProcessor);

        static bool IsActivityProcessor(ServiceDescriptor descriptor) =>
            descriptor.ServiceType == typeof(BaseProcessor<Activity>);
    }

    [Fact]
    public void AddClientTelemetrySender_BuffersToTraceFiles_UnlessRulesAreBypassed()
    {
        var services = new ServiceCollection().AddClientTelemetrySender(bypassRules: false);

        var sender = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ITelemetrySender));
        Assert.Equal(typeof(FileTelemetrySender), sender.ImplementationType);
    }

    [Fact]
    public void AddClientTelemetrySender_InLocalMode_ExportsAsTheClient_AndWritesNoFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "azclips-local-mode-" + Guid.NewGuid().ToString("N"));
        try
        {
            var reports = new List<string>();
            var services = new ServiceCollection();
            services.AddSingleton(new ClientMetadata(ClientType.TUI, Guid.NewGuid().ToString()));
            services.AddSingleton<IPersistenceStore>(new FilePersistenceStore(root));
            services.RegisterTelemetryServices(bypassRules: true);
            services.AddClientTelemetrySender(
                bypassRules: true, new LocalCollector(new Uri("http://localhost:4317"), _ => false, reports.Add));
            using var container = services.BuildServiceProvider();

            // The pipeline CLITelemetryProvider builds: process name, filter processors, then the sender.
            var sourceName = nameof(AddClientTelemetrySender_InLocalMode_ExportsAsTheClient_AndWritesNoFiles);
            var builder = Sdk.CreateTracerProviderBuilder()
                .AddSource(sourceName)
                .ConfigureResource(resource => resource.AddService("az"));
            foreach (var processor in container.GetServices<BaseProcessor<Activity>>())
                builder.AddProcessor(processor);
            var sender = container.GetRequiredService<ITelemetrySender>();
            sender.ConfigureExporter(builder);
            using (var provider = builder.Build()!)
            {
                using var source = new ActivitySource(sourceName);
                using (var activity = source.StartActivity("command"))
                    activity?.SetTag("commandParameters", "-password secret");
                Assert.Equal("TUI", provider.GetResource().Attributes
                    .Single(attribute => attribute.Key == "service.name").Value);
            }

            Assert.IsType<DirectTelemetrySender>(sender);
            Assert.Single(reports);
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
