// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

/// <summary>
/// Accounts extension dependencies needed by Accounts processors.
/// </summary>
public interface IAccountsProcessorDependencies
{
    IAuthService AuthService { get; }
    IProfileService ProfileService { get; }
    ISubscriptionService SubscriptionService { get; }
    IServicePrincipalSecretStore ServicePrincipalSecretStore { get; }
    ILoggingService LoggingService { get; }
    IAssemblyLoadingService AssemblyLoadingService { get; }
    ClientMetadata ClientMetadata { get; }
}
