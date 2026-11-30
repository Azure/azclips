// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Core.DependencyInjection;

internal sealed class AccountsProcessorDependencies(
    IAuthService authService,
    IProfileService profileService,
    ISubscriptionService subscriptionService,
    IServicePrincipalSecretStore servicePrincipalSecretStore,
    ILoggingService loggingService,
    IAssemblyLoadingService assemblyLoadingService,
    ClientMetadata clientMetadata) : IAccountsProcessorDependencies
{
    public IAuthService AuthService { get; } = authService;
    public IProfileService ProfileService { get; } = profileService;
    public ISubscriptionService SubscriptionService { get; } = subscriptionService;
    public IServicePrincipalSecretStore ServicePrincipalSecretStore { get; } = servicePrincipalSecretStore;
    public ILoggingService LoggingService { get; } = loggingService;
    public IAssemblyLoadingService AssemblyLoadingService { get; } = assemblyLoadingService;
    public ClientMetadata ClientMetadata { get; } = clientMetadata;
}
