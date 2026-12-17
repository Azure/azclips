// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

public sealed class UserAgentProvider(string? userAgent) : IUserAgentProvider
{
    public const string PreviewProduct = "azclips/public-preview";

    public static UserAgentProvider None { get; } = new(null);
    public string? UserAgent { get; } = userAgent;
}
