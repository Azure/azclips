// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;
using Benchmark.Stubs;
using BenchmarkDotNet.Attributes;

namespace Benchmark.Tests;

public class BenchmarkFixtureTests
{
    [Theory]
    [InlineData("KeyVault", "CLI.KeyVaultBenchmarks.SetSecret", "keyVault", "setSecret.json")]
    [InlineData("KeyVault", "PS.KeyVaultBenchmarks.SetSecret", "keyVault", "setSecret.json")]
    [InlineData("KeyVault", "CLI.KeyVaultBenchmarks.ListCertificates", "keyVault", "listCertificates.json")]
    [InlineData("Compute", "PS.VirtualMachineBenchmarks.CreateVirtualMachine", "compute", "createVirtualMachine.json")]
    public void ForBenchmark_PicksTheFixtureNamedAfterExtensionAndMethod(
        string extension, string benchmarkName, string folder, string file)
    {
        var fixture = BenchmarkFixture.ForBenchmark(extension, benchmarkName);

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Fixtures", folder, file), fixture.FilePath);
    }

    [Theory]
    [InlineData("KeyVault")]
    [InlineData("Compute")]
    public void EveryBenchmarkMethodHasALoadableFixture(string extension)
    {
        var methods = typeof(BenchmarkExtensionAttribute).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<BenchmarkExtensionAttribute>()?.Name == extension)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.IsDefined(typeof(BenchmarkAttribute)))
            .Select(method => method.Name)
            .Distinct()
            .ToList();

        Assert.NotEmpty(methods);
        Assert.All(methods, method => BenchmarkFixture.Load(extension, method));
    }

    [Fact]
    public void Load_MissingFixture_ThrowsWithTheExpectedPath()
    {
        var exception = Assert.Throws<FileNotFoundException>(() => BenchmarkFixture.Load("KeyVault", "NoSuchBenchmark"));

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Fixtures", "keyVault", "noSuchBenchmark.json"), exception.FileName);
    }

    [Theory]
    [InlineData("GET", "https://any.host/secrets?b=2&a=1", true)]
    [InlineData("GET", "https://other.host/Secrets/?api-version=2025-07-01&a=1&b=2", true)]
    [InlineData("PUT", "https://any.host/secrets?a=1&b=2", false)]
    [InlineData("GET", "https://any.host/secrets?a=1", false)]
    [InlineData("GET", "https://any.host/secrets?a=1&b=2&c=3", false)]
    public void TryGetBody_MatchesMethodPathAndQuery_IgnoringHostApiVersionOrderAndCase(string method, string url, bool matches)
    {
        var fixture = BenchmarkFixture.Parse("test.json", """{ "GET /secrets?a=1&b=2": { "ok": true } }""");
        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        Assert.Equal(matches, fixture.TryGetBody(request, out var body));
        Assert.Equal(matches ? """{ "ok": true }""" : null, body);
    }

    [Theory]
    [InlineData("GET /Microsoft.Network/virtualNetworks/bench-vnet", "https://management.azure.com/subscriptions/0000/resourceGroups/bench-rg/providers/Microsoft.Network/virtualNetworks/bench-vnet?api-version=2025-05-01")]
    [InlineData("GET /Microsoft.Compute/virtualMachines", "https://management.azure.com/subscriptions/0000/providers/Microsoft.Compute/virtualMachines?api-version=2025-11-01")]
    [InlineData("GET /resourcegroups/bench-rg", "https://management.azure.com/subscriptions/0000/resourcegroups/bench-rg?api-version=2021-04-01")]
    [InlineData("GET /secrets/bench-secret", "https://bench-vault.vault.azure.net/secrets/bench-secret?api-version=2025-07-01")]
    public void TryGetBody_MatchesShortKeysAgainstFullArmPaths(string key, string url)
    {
        var fixture = BenchmarkFixture.Parse("test.json", $$"""{ "{{key}}": {} }""");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        Assert.True(fixture.TryGetBody(request, out _));
    }

    [Fact]
    public void Parse_KeyWithoutMethod_Throws() =>
        Assert.Throws<InvalidDataException>(() => BenchmarkFixture.Parse("test.json", """{ "/secrets": {} }"""));

    [Fact]
    public void Parse_KeysThatNormalizeToTheSameKey_Throws()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            BenchmarkFixture.Parse("test.json", """{ "GET /secrets?a=1&b=2": {}, "GET /secrets?b=2&a=1": {} }"""));

        Assert.Contains("test.json", exception.Message);
    }
}
