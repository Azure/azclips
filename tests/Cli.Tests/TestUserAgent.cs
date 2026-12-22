// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Authentication;
using Core.Runtime;
using Moq;

namespace Cli.Tests;

internal static class TestUserAgent
{
    public const string Expected = "AZURECLI/0.0.0-test azclips/public-preview";
    public static SubscriptionService CreateService(HttpClient http) => new(http, Mock.Of<ILoggingService>(),
        new UserAgentProvider(Expected));
}
