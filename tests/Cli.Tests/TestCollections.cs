// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Xunit;

namespace Cli.Tests;

[CollectionDefinition(AzclipsServiceProviderCollectionDefinition.Name, DisableParallelization = true)]
public sealed class AzclipsServiceProviderCollectionDefinition
{
    public const string Name = "Azclips Service Provider Tests";
}

[CollectionDefinition(CliProcessStateCollectionDefinition.Name, DisableParallelization = true)]
public sealed class CliProcessStateCollectionDefinition
{
    public const string Name = "Cli Process State Tests";
}

[CollectionDefinition("Extension Load Tracker Tests", DisableParallelization = true)]
public sealed class ExtensionLoadTrackerCollectionDefinition
{
}
