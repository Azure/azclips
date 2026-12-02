using System.Text.Json;
using BicepCreateDemo;

VmPlanRequest? request = null;
try
{
    request = JsonSerializer.Deserialize<VmPlanRequest>(await Console.In.ReadToEndAsync(),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidOperationException("Supply the planning request on stdin.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    using var backend = new HttpClientHandler { AllowAutoRedirect = false };
    var result = await VmPlanExporter.ExportAsync(request, backend, deadline.Token);
    Console.WriteLine(result.ToJsonString());
    return 0;
}
catch (Exception error)
{
    string message = error.ToString();
    foreach (string? secret in new[] { request?.Password, request?.AccessToken })
        if (!string.IsNullOrEmpty(secret)) message = message.Replace(secret, "<redacted>", StringComparison.Ordinal);
    Console.Error.WriteLine(message);
    return 1;
}
