// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Authentication.Tests;

// Tests that set the process-wide MsalTokenCacheFactory.ForcePlaintextForTests must not run in parallel.
[CollectionDefinition("Token Cache Tests", DisableParallelization = true)]
public sealed class TokenCacheCollectionDefinition
{
}
