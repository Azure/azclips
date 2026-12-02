using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;

namespace Scenario.Tests;

internal sealed class VmBicepDemoPlanCompleteException : Exception { }

internal sealed class VmBicepDemoPlanningHandler : DelegatingHandler
{
    private readonly Dictionary<string, JsonObject> planned = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> selected;
    private readonly string imagePath;
    internal List<HttpMethod> ForwardedMethods { get; } = [];
    internal int ForwardedReads { get; private set; }
    internal int PlannedResources => planned.Count;

    internal VmBicepDemoPlanningHandler(string subscription, string group, HttpMessageHandler inner) : base(inner)
    {
        string prefix = $"/subscriptions/{subscription}/resourceGroups/{group}/providers/";
        selected = new(StringComparer.OrdinalIgnoreCase)
        {
            [prefix + "Microsoft.Network/networkSecurityGroups/scenario-vmNSG"] = "2025-05-01",
            [prefix + "Microsoft.Network/publicIPAddresses/scenario-vmPublicIP"] = "2025-05-01",
            [prefix + "Microsoft.Network/virtualNetworks/scenario-vm-vnet"] = "2025-05-01",
            [prefix + "Microsoft.Network/networkInterfaces/scenario-vmVMNic"] = "2025-05-01",
            [prefix + "Microsoft.Compute/virtualMachines/scenario-vm"] = "2025-11-01",
        };
        imagePath = $"/subscriptions/{subscription}/providers/Microsoft.Compute/locations/westus2/" +
            "publishers/MicrosoftWindowsServer/artifacttypes/vmimage/offers/WindowsServer/" +
            "skus/2022-datacenter-azure-edition/versions";
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Uri uri = request.RequestUri ?? throw new InvalidOperationException("Planning request has no URI.");
        if (uri.Scheme != "https" || uri.Host != "management.azure.com")
            throw new InvalidOperationException("The demo planner only accepts qualified ARM requests.");
        string path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (request.Method == HttpMethod.Get &&
            (path.Equals(imagePath, StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith(imagePath + "/", StringComparison.OrdinalIgnoreCase) &&
             !path[(imagePath.Length + 1)..].Contains('/')))
        {
            ForwardedReads++;
            ForwardedMethods.Add(request.Method);
            return await base.SendAsync(request, token);
        }
        if (request.Method == HttpMethod.Put && selected.TryGetValue(path, out string? version))
        {
            if (HttpUtility.ParseQueryString(uri.Query)["api-version"] != version)
                throw new InvalidOperationException("Unqualified demo planning API version.");
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!.AsObject();
            if (!planned.TryAdd(path, body))
                throw new InvalidOperationException("The demo planner rejects duplicate resource operations.");
            if (path.Contains("/Microsoft.Compute/virtualMachines/", StringComparison.OrdinalIgnoreCase))
                throw new VmBicepDemoPlanCompleteException();
            body["id"] = path;
            body["name"] = path.Split('/')[^1];
            if (path.Contains("/virtualNetworks/", StringComparison.OrdinalIgnoreCase))
                foreach (JsonNode? subnet in body["properties"]!["subnets"]!.AsArray())
                    subnet!["id"] = $"{path}/subnets/{subnet["name"]!.GetValue<string>()}";
            return Response(body);
        }
        if (request.Method == HttpMethod.Get && selected.ContainsKey(path))
            return planned.TryGetValue(path, out JsonObject? value) ? Response(value) :
                Response(new JsonObject { ["error"] = new JsonObject { ["code"] = "ResourceNotFound" } }, HttpStatusCode.NotFound);
        throw new InvalidOperationException($"Unsupported demo planning operation: {request.Method} {path}");
    }

    private static HttpResponseMessage Response(JsonObject body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
