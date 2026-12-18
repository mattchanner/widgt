// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Packaging;

/// <summary>Turns the <c>origin</c> of an <c>&lt;access&gt;</c> element into a web origin, or rejects it.</summary>
public static class OriginNormalizer
{
    private static readonly string[] Schemes = ["http", "https", "ws", "wss"];

    /// <summary>
    /// Gets <c>scheme://host[:port]</c> from an absolute http, https, ws or wss URL: lower case, international names in
    /// their ASCII (punycode) form, any path, query or user name dropped, and the port only when it is not the scheme's
    /// default. Anything else is rejected.
    /// </summary>
    public static bool TryNormalize(string? value, out string origin)
    {
        origin = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Any(IsUnsafe))
            return false;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !Schemes.Contains(uri.Scheme))
            return false;
        if (uri.HostNameType is UriHostNameType.Unknown || uri.Host.Length == 0)
            return false;

        // IdnHost is the ASCII (punycode) form: CSP hosts and HTTP header values must be ASCII.
        var normalized = uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.IdnHost}"
            : $"{uri.Scheme}://{uri.IdnHost}:{uri.Port}";
        if (normalized.Any(c => c is < '!' or > '~'))
            return false;

        origin = normalized;
        return true;
    }

    /// <summary>Separators that would split a CSP source list, and characters that can't be seen.</summary>
    private static bool IsUnsafe(char c) =>
        char.IsWhiteSpace(c)
        || c is ';' or ',' or '*' or '\''
        || char.GetUnicodeCategory(c)
            is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.Control
                or System.Globalization.UnicodeCategory.LineSeparator
                or System.Globalization.UnicodeCategory.ParagraphSeparator
                or System.Globalization.UnicodeCategory.SpaceSeparator;
}
