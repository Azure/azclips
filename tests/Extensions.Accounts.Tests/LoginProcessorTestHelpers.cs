// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;
using Core.Abstractions;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;

namespace Extensions.Accounts.Tests;

internal static class LoginProcessorTestHelpers
{
    private static void SetBaseField(LoginProcessor processor, string name, object value) =>
        typeof(LoginProcessorBase)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(processor, value);

    internal static void InitializeFromServiceProvider(LoginProcessor processor)
    {
        SetBaseField(processor, "AuthService", AzclipsServiceProvider.GetRequiredService<IAuthService>());
        SetBaseField(processor, "ProfileService", AzclipsServiceProvider.GetRequiredService<IProfileService>());
        SetBaseField(processor, "SubscriptionService", AzclipsServiceProvider.GetRequiredService<ISubscriptionService>());
        SetBaseField(processor, "ServicePrincipalSecretStore", AzclipsServiceProvider.GetRequiredService<IServicePrincipalSecretStore>());
        SetBaseField(processor, "LoggingService", AzclipsServiceProvider.GetRequiredService<ILoggingService>());
        SetBaseField(processor, "ClientMetadata", AzclipsServiceProvider.GetRequiredService<ClientMetadata>());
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
    internal static string ResolveParameterSet(LoginProcessor processor)
    {
        InitializeFromServiceProvider(processor);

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
