// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

public interface IUserAgentProvider
{
    string? UserAgent { get; }
}

public sealed class UserAgentProvider(string? userAgent) : IUserAgentProvider
{
    public static UserAgentProvider None { get; } = new(null);
    public string? UserAgent { get; } = userAgent;
}
