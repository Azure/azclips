// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Core.DependencyInjection;

public sealed class AzclipsServiceProviderHost
{
    public void PrependRegistration(Action<IServiceCollection> configure) =>
        AzclipsServiceProvider.PrependRegistration(configure);

    public void OverrideRegistration(Action<IServiceCollection> configure) =>
        AzclipsServiceProvider.OverrideRegistration(configure);

    public void Initialize(ClientMetadata metadata) =>
        AzclipsServiceProvider.Initialize(metadata);

    public void Dispose() => AzclipsServiceProvider.Dispose();
}
