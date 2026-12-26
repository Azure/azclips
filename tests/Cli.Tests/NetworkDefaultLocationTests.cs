// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Text;
using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.Network.Processors;
using Xunit;
using Tests.Common.Stubs;

namespace Cli.Tests;

/// <summary>
/// The four Network create commands take the location of the resource group when the caller gives none.
/// </summary>
public class NetworkDefaultLocationTests
{
    private const string SubscriptionId = "282bb33f-067d-4179-a7a4-b833c13af735";
    private const string ResourceGroupName = "my-rg";

    public static TheoryData<string> Commands => ["vnet", "nsg", "nic", "public-ip"];

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task Create_WithoutLocation_PutsTheResourceGroupLocation(string command)
    {
        var (requests, _) = await RunCreateAsync(command, _ => Json("""{ "location": "westus2" }"""));

        Assert.Equal(HttpMethod.Get, requests[0].Method);
        Assert.Equal($"/subscriptions/{SubscriptionId}/resourcegroups/{ResourceGroupName}", requests[0].Path, ignoreCase: true);
        var put = Assert.Single(requests, request => request.Method == HttpMethod.Put);
        Assert.Equal("westus2", JsonDocument.Parse(put.Body!).RootElement.GetProperty("location").GetString());
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task Create_ResourceGroupReadFails_ReportsTheAzureErrorOnceAndSendsNoPut(string command)
    {
        var publisher = new FakeEventPublisher();
        var (requests, error) = await RunCreateAsync(command, _ => Json(
            """{ "error": { "code": "ResourceGroupNotFound", "message": "Resource group 'my-rg' could not be found." } }""",
            HttpStatusCode.NotFound), publisher);

        Assert.Equal(HttpStatusCode.NotFound, Assert.IsType<HttpRequestException>(error).StatusCode);
        Assert.Single(publisher.PublishedIds, id => id == Events.ResourceOperationFailed);
        Assert.DoesNotContain(requests, request => request.Method == HttpMethod.Put);
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task Create_ResourceGroupHasNoLocation_ReportsLocationAndSendsNoPut(string command)
    {
        var (requests, error) = await RunCreateAsync(command, _ => Json("""{ "name": "my-rg" }"""));

        Assert.Contains("--location", Assert.IsType<InvalidInputException>(error).Message);
        Assert.DoesNotContain(requests, request => request.Method == HttpMethod.Put);
    }

    private static async Task<(List<(HttpMethod Method, string Path, string? Body)> Requests, Exception? Error)> RunCreateAsync(
        string command,
        Func<HttpRequestMessage, HttpResponseMessage> readResourceGroup,
        FakeEventPublisher? publisher = null)
    {
        var requests = new List<(HttpMethod Method, string Path, string? Body)>();
        var pipeline = new FakeHttpPipeline((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            requests.Add((request.Method, path, request.Content?.ReadAsStringAsync().GetAwaiter().GetResult()));
            return path.Contains("/providers/", StringComparison.OrdinalIgnoreCase)
                ? Json("""{ "name": "created", "location": "westus2", "properties": { "provisioningState": "Succeeded" } }""")
                : readResourceGroup(request);
        })
        { PollingInterval = 0 };
        var profile = new Profile { TenantId = "test-tenant", SubscriptionId = SubscriptionId };
        IProcessor processor = CreateProcessor(command);
        processor.Init(new ProcessorContext(
            pipeline, publisher ?? new FakeEventPublisher(), new FakeAuthHandler(profile), new FakeOutputHandler(), Profile: profile));

        Exception? error = await Record.ExceptionAsync(processor.ProcessAsync);
        return (requests, error);
    }

    private static IProcessor CreateProcessor(string command) => command switch
    {
        "vnet" => new CreateOrUpdateVirtualNetworksProcessor_Customization
        {
            SubscriptionId = SubscriptionId,
            ResourceGroupName = ResourceGroupName,
            VirtualNetworkName = "my-vnet",
        },
        "nsg" => new CreateOrUpdateNetworkSecurityGroupsProcessor_Customization
        {
            SubscriptionId = SubscriptionId,
            ResourceGroupName = ResourceGroupName,
            NetworkSecurityGroupName = "my-nsg",
        },
        "nic" => new CreateOrUpdateNetworkInterfacesProcessor_Customization
        {
            SubscriptionId = SubscriptionId,
            ResourceGroupName = ResourceGroupName,
            NetworkInterfaceName = "my-nic",
            Subnet = "default",
            VnetName = "my-vnet",
        },
        "public-ip" => new CreateOrUpdatePublicIPAddressesProcessor_Customization
        {
            SubscriptionId = SubscriptionId,
            ResourceGroupName = ResourceGroupName,
            PublicIpAddressName = "my-pip",
        },
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
    };

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}