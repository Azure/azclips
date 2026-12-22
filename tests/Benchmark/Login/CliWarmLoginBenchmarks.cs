// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using Perfolizer.Mathematics.OutlierDetection;

namespace Benchmark.Login;

/// <summary>
/// CLI login client time, warm: a fresh az process per login with the OS page cache hot. Outliers
/// are kept because the target is P95, and dropping the slow tail would hide exactly what it measures.
/// </summary>
[SimpleJob(RunStrategy.Monitoring, warmupCount: 10, iterationCount: 200, invocationCount: 1)]
[Outliers(OutlierMode.DontRemove)]
[Config(typeof(LoginBenchmarkConfig))]
public class CliWarmLoginBenchmarks : LoginBenchmarkBase
{
    [Benchmark(Description = "login --service-principal (secret)")]
    public void ServicePrincipalSecret() => RunLogin(ServicePrincipalSecretArgs);

    [Benchmark(Description = "login --use-device-code")]
    public void DeviceCode() => RunLogin(DeviceCodeArgs);
}
