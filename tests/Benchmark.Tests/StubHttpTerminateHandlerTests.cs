// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Benchmark.Stubs;

namespace Benchmark.Tests;

public class StubHttpTerminateHandlerTests
{
    private static readonly BenchmarkFixture s_fixture =
        BenchmarkFixture.Parse("test.json", """{ "GET /secrets": { "ok": true } }""");

    [Fact]
    public async Task MatchedRequest_ReturnsFixtureBodyWithZeroRetryAfter()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://bench-vault.vault.azure.net/secrets?api-version=2025-07-01");

        using var response = await new StubHttpTerminateHandler(s_fixture).SendAsync(request, null!, null!);

        Assert.Equal("""{ "ok": true }""", await response.Content.ReadAsStringAsync());
        Assert.Equal(TimeSpan.Zero, response.Headers.RetryAfter!.Delta);
        Assert.Same(request, response.RequestMessage);
    }

    [Fact]
    public async Task UnmatchedRequest_ThrowsNamingTheKeyAndFixture()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://bench-vault.vault.azure.net/certificates?api-version=2025-07-01&maxresults=1");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new StubHttpTerminateHandler(s_fixture).SendAsync(request, null!, null!));

        Assert.Contains("'GET /certificates?maxresults=1'", exception.Message);
        Assert.Contains("test.json", exception.Message);
    }
}
