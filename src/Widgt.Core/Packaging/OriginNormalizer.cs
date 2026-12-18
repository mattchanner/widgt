// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Packaging;

/// <summary>Turns the <c>origin</c> of an <c>&lt;access&gt;</c> element into a web origin, or rejects it.</summary>
public static class OriginNormalizer
{
    private static readonly string[] Schemes = ["http", "https", "ws", "wss"];

    /// <summary>
    /// Gets <c>scheme://host[:port]</c> from an absolute http, https, ws or wss URL: lower case, any path, query or
    /// user name dropped, and the port only when it is not the scheme's default. Anything else is rejected.
    /// </summary>
    public static bool TryNormalize(string? value, out string origin)
    {
        origin = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Any(c => char.IsWhiteSpace(c) || c is ';' or ',' or '*' or '\''))
            return false;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !Schemes.Contains(uri.Scheme))
            return false;
        if (uri.HostNameType is UriHostNameType.Unknown || uri.Host.Length == 0)
            return false;

        origin = uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
        return true;
    }
}
