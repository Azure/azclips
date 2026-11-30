// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Core.Abstractions;

public record ProcessorContext
    (IRuntimeHttpPipeline HttpPipeline,
     IEventPublisher Publisher,
     IAuthHandler AuthHandler,
     IOutputHandler OutputHandler,
     Profile? Profile = null)
{
    public IAuthService? AuthService { get; init; }
    public IProfileService? ProfileService { get; init; }
    public ISubscriptionService? SubscriptionService { get; init; }
    public IServicePrincipalSecretStore? ServicePrincipalSecretStore { get; init; }
    public ClientMetadata? ClientMetadata { get; init; }
    public ILoggingService? LoggingService { get; init; }
}