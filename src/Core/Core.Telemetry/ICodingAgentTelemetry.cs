// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Telemetry;

// Narrow abstraction so DefaultTelemetryProvider (and its subclasses) depend on "what is the
// coding agent" rather than on IEnvironment/environment-variable mechanics directly.
public interface ICodingAgentTelemetry
{
    string Resolve();
}
