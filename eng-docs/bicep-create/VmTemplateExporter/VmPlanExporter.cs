using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Core.Abstractions;
using Core.Cli;
using Core.Cli.Parser;
using Core.Configuration.Abstractions;
using Core.DependencyInjection;
using Core.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace BicepCreateDemo;

internal sealed record VmPlanRequest(string SubscriptionId, string ResourceGroup, string Password,
    string AccessToken, DateTimeOffset ExpiresOn, string TenantId);

internal static class VmPlanExporter
{
    internal static string[] Arguments(string subscription, string group, string password) =>
    [
        "vm", "create", "--subscription-id", subscription, "--name", "scenario-vm",
        "--location", "westus2", "--resource-group", group, "--size", "Standard_D2ds_v6",
        "--image", "MicrosoftWindowsServer:WindowsServer:2022-datacenter-azure-edition:latest",
        "--admin-username", "azadmin", "--admin-password", password,
        "--virtual-network-name", "scenario-vm-vnet", "--subnet-names", "default",
        "--subnet-address-prefixes", "10.0.0.0/24", "--address-prefixes", "10.0.0.0/16",
    ];

    internal static async Task<JsonObject> ExportAsync(VmPlanRequest input, HttpMessageHandler backend, CancellationToken token)
    {
        if (!Guid.TryParse(input.SubscriptionId, out _) || !Guid.TryParse(input.TenantId, out _) ||
            !Regex.IsMatch(input.ResourceGroup, "^scenario-vm-bicep-demo-[a-f0-9]{12}$") ||
            string.IsNullOrWhiteSpace(input.Password) || string.IsNullOrWhiteSpace(input.AccessToken) ||
            input.ExpiresOn <= DateTimeOffset.UtcNow)
            throw new ArgumentException("Supply a qualified demo scope, password, and unexpired ARM authorization.");

        using var planner = new VmBicepDemoPlanningHandler(input.SubscriptionId, input.ResourceGroup, backend);
        AzclipsServiceProvider.Dispose();
        try
        {
            AzclipsServiceProvider.OverrideRegistration(services =>
            {
                services.AddSingleton<IAssemblyLoadingProvider, ComputeAssembly>();
                services.AddSingleton<ITelemetryService, NoTelemetry>();
                services.AddSingleton<IConfigurationProvider, MemoryConfiguration>();
                services.AddSingleton<IProfileService>(new ReadOnlyProfile(input));
                services.AddSingleton<IAuthService>(new ReadOnlyAuth(input));
                services.AddSingleton<IHttpClientFactory>(new PlanningClients(planner));
                services.AddSingleton<PropertyParser>();
                services.AddSingleton<IArgumentParsingProvider, CLIArgumentParsingProvider>();
            });
            AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "04b07795-8ddb-461a-bbee-02f9e1bf7b46"));
            var registry = new ExtensionRegistry();
            registry.Extensions["Microsoft.Azure.Azclips.Extensions.Compute"] = new ExtensionRegistryEntry
            {
                Version = "1.0.0", Namespaces = ["vm"],
                Contributions = [new Contribution { Verb = "vm", Path = "create" }],
            };
            var dispatcher = new ExtensionDispatcher(new ExtensionResolver(new ReadOnlyRegistry(registry)),
                () => LeafIndex.Build(registry));
            string[] arguments = Arguments(input.SubscriptionId, input.ResourceGroup, input.Password);
            var invocation = dispatcher.Parse(arguments);
            Task Quiet(object value, CancellationToken cancellation) => Task.CompletedTask;
            Task Diagnostic(object value, CancellationToken cancellation)
            {
                Console.Error.WriteLine(value.ToString()?.Replace(input.Password, "<redacted>", StringComparison.Ordinal)
                    .Replace(input.AccessToken, "<redacted>", StringComparison.Ordinal));
                return Task.CompletedTask;
            }
            var streams = new OutputStreams(
                (_, _) => throw new InvalidOperationException("Planning unexpectedly produced a VM result."),
                Quiet, Quiet, Diagnostic,
                (value, _) => throw new InvalidOperationException(value.ToString()), Quiet);
            using var session = AzclipsServiceProvider.GetRequiredService<IEngine>()
                .OpenExecutionSession(invocation, streams, token);
            try
            {
                await session.RunAsync();
                throw new InvalidOperationException("Customization did not reach the guarded VM operation.");
            }
            catch (VmBicepDemoPlanCompleteException)
            {
                return new JsonObject
                {
                    ["command"] = JsonSerializer.SerializeToNode(arguments.Select(value => value == input.Password ? "<in-memory>" : value)),
                    ["capture"] = planner.Capture(input.SubscriptionId, input.ResourceGroup),
                    ["plannedResourceCount"] = planner.PlannedResources,
                    ["planningForwardedMutations"] = planner.ForwardedMethods.Count(method => method != HttpMethod.Get),
                    ["imageMetadataReads"] = planner.ForwardedReads,
                };
            }
        }
        finally { AzclipsServiceProvider.Dispose(); }
    }

    private sealed class ComputeAssembly : IAssemblyLoadingProvider
    {
        public IList<InstalledExtensionRef>? GetAllInstalledExtensions() => null;
        public Assembly LoadExtension(string extensionName, string? extensionVersion = null) =>
            extensionName == "Compute" ? typeof(Microsoft.Azure.Azclips.Extensions.Compute.ExtensionIndex).Assembly :
            throw new InvalidOperationException($"The demo cannot load extension {extensionName}.");
    }

    private sealed class PlanningClients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ReadOnlyRegistry(ExtensionRegistry registry) : IExtensionRegistryStore
    {
        public ExtensionRegistry Load() => registry;
        public void Save(ExtensionRegistry value) => throw new NotSupportedException("The exporter cannot persist extensions.");
    }

    private sealed class MemoryConfiguration : IConfigurationProvider
    {
        public string GetConfigFilePath() => "<demo-memory>";
        public Task<JsonObject> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JsonObject { ["telemetry"] = new JsonObject { ["enabled"] = false } });
        public Task WriteAsync(JsonObject configuration, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The exporter cannot persist configuration.");
    }

    private sealed class ReadOnlyAuth(VmPlanRequest input) : IAuthService
    {
        public Task<AuthResult> AcquireTokenSilentlyAsync(string[]? scopes, string? tenantId, bool promptOnError = false,
            CancellationToken cancellationToken = default, Profile? profile = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AuthResult
            {
                AccessToken = input.AccessToken, ExpiresOn = input.ExpiresOn,
                TenantId = input.TenantId, Scopes = scopes ?? [], CorrelationId = Guid.Empty,
            });
        }
        public Task<bool> CanAcquireTokenSilentlyAsync(string? tenantId, Profile profile, CancellationToken cancellationToken = default) =>
            Task.FromResult(input.ExpiresOn > DateTimeOffset.UtcNow);
        public Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The exporter requires existing Azure CLI authorization.");
        public Task LogoutAsync(string profileName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The exporter cannot change authentication.");
    }

    private sealed class ReadOnlyProfile(VmPlanRequest input) : IProfileService
    {
        private readonly Profile profile = new()
        {
            Name = "demo", SubscriptionId = input.SubscriptionId, TenantId = input.TenantId, CloudName = "AzureCloud",
        };
        public List<string> GetProfileKeysForDefault() => ["SubscriptionId"];
        public string? GetProfileValueByKey(Profile? value, string key) =>
            key == "SubscriptionId" ? value?.SubscriptionId : throw new NotSupportedException($"Unsupported profile default: {key}");
        public Task<IReadOnlyCollection<Profile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<Profile>>([profile]);
        public Task<Profile?> GetProfileAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<Profile?>(name == profile.Name ? profile : null);
        public Task<string?> GetActiveProfileNameAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(profile.Name);
        public Task<Profile?> GetActiveProfileAsync(CancellationToken cancellationToken = default) => Task.FromResult<Profile?>(profile);
        public Task SaveProfileAsync(Profile value, CancellationToken cancellationToken = default) => throw ReadOnly();
        public Task SaveAndActivateProfileAsync(Profile value, CancellationToken cancellationToken = default) => throw ReadOnly();
        public Task<bool> RemoveProfileAsync(string name, CancellationToken cancellationToken = default) => throw ReadOnly();
        public Task SetActiveProfileNameAsync(string? name, CancellationToken cancellationToken = default) => throw ReadOnly();
        private static NotSupportedException ReadOnly() => new("The exporter cannot persist profiles.");
    }

    private sealed class NoTelemetry : ITelemetryService
    {
        public Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal, DateTimeOffset startTime = default) => null;
        public Activity? StartRootActivity(DateTimeOffset startTime = default, string? name = null) => null;
        public TelemetryActivityScope? StartActivityWithParent(string name, ActivityContext parentContext,
            ActivityKind kind = ActivityKind.Internal, DateTimeOffset startTime = default) => null;
        public TelemetryActivityScope? StartIndependentRootActivity(string name, ActivityKind kind = ActivityKind.Server,
            DateTimeOffset startTime = default, bool activate = true) => null;
        public Activity? TagInvocation(CommandInvocation commandInvocation) => null;
        public Activity? AddTag(string propertyName, object? value, Activity? activity = null) => null;
        public void Dispose() { }
    }
}
