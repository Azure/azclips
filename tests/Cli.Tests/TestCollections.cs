// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Xunit;

namespace Cli.Tests;

[CollectionDefinition("Azclips Service Provider Tests", DisableParallelization = true)]
public sealed class AzclipsServiceProviderCollectionDefinition
{
}

[CollectionDefinition("Cli Process State Tests", DisableParallelization = true)]
public sealed class CliProcessStateCollectionDefinition
{
}

[CollectionDefinition("Extension Load Tracker Tests", DisableParallelization = true)]
public sealed class ExtensionLoadTrackerCollectionDefinition
{
}
