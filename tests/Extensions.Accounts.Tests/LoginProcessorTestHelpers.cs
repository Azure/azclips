// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;
using Moq;

namespace Extensions.Accounts.Tests;

internal static class LoginProcessorTestHelpers
{
    private static void SetBaseField(LoginProcessor processor, string name, object value) =>
        typeof(LoginProcessorBase)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(processor, value);

    internal static IAccountsProcessorDependencies CreateAccountsDependencies(
        IAuthService? auth = null,
        IProfileService? profiles = null,
        ISubscriptionService? subscriptions = null,
        IServicePrincipalSecretStore? servicePrincipalSecrets = null,
        ILoggingService? logging = null,
        IAssemblyLoadingService? assemblyLoading = null,
        ClientMetadata? clientMetadata = null)
    {
        var dependencies = new Mock<IAccountsProcessorDependencies>(MockBehavior.Strict);
        dependencies.SetupGet(value => value.AuthService).Returns(auth ?? Mock.Of<IAuthService>());
        dependencies.SetupGet(value => value.ProfileService).Returns(profiles ?? Mock.Of<IProfileService>());
        dependencies.SetupGet(value => value.SubscriptionService).Returns(subscriptions ?? Mock.Of<ISubscriptionService>());
        dependencies.SetupGet(value => value.ServicePrincipalSecretStore).Returns(servicePrincipalSecrets ?? Mock.Of<IServicePrincipalSecretStore>());
        dependencies.SetupGet(value => value.LoggingService).Returns(logging ?? Mock.Of<ILoggingService>());
        dependencies.SetupGet(value => value.AssemblyLoadingService).Returns(assemblyLoading ?? Mock.Of<IAssemblyLoadingService>());
        dependencies.SetupGet(value => value.ClientMetadata).Returns(clientMetadata ?? new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        return dependencies.Object;
    }

    internal static void InitializeFromDependencies(LoginProcessor processor, IAccountsProcessorDependencies dependencies)
    {
        SetBaseField(processor, "AuthService", dependencies.AuthService);
        SetBaseField(processor, "ProfileService", dependencies.ProfileService);
        SetBaseField(processor, "SubscriptionService", dependencies.SubscriptionService);
        SetBaseField(processor, "ServicePrincipalSecretStore", dependencies.ServicePrincipalSecretStore);
        SetBaseField(processor, "LoggingService", dependencies.LoggingService);
        SetBaseField(processor, "ClientMetadata", dependencies.ClientMetadata);
    }

    private static object? InvokeUnwrapped(this MethodInfo method, object target, params object?[] args)
    {
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw; // unreachable
        }
    }

    /// <summary>
    /// Initializes the parameter-set resolver (normally done by <c>Init</c>), validates individual
    /// values as <c>ProcessAsync</c> does, and resolves the active set for the processor's
    /// current arguments. Throws the processor's usage error when none/several match.
    /// </summary>
    internal static string ResolveParameterSet(LoginProcessor processor, IAccountsProcessorDependencies dependencies)
    {
        InitializeFromDependencies(processor, dependencies);

        typeof(LoginProcessorBase)
            .GetMethod("ConfigureParameterSets", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(processor, null);

        typeof(LoginProcessor)
            .GetMethod("ValidateParameterValues", BindingFlags.NonPublic | BindingFlags.Instance)!
            .InvokeUnwrapped(processor);

        var parameterSet = Assert.IsType<string>(typeof(LoginProcessor)
            .GetMethod("ResolveParameterSet", BindingFlags.NonPublic | BindingFlags.Instance)!
            .InvokeUnwrapped(processor));

        typeof(LoginProcessor)
            .GetMethod("ValidateParameterSet", BindingFlags.NonPublic | BindingFlags.Instance)!
            .InvokeUnwrapped(processor, parameterSet);

        return parameterSet;
    }
}
