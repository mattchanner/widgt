// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.AspNetCore.Security;

/// <summary>
/// Builds the Content-Security-Policy that limits a widget to its own server plus the origins it asks for with
/// <c>&lt;access origin&gt;</c> (W3C WARP). Inline and eval'd script stay allowed: the policy is about where a widget
/// talks, not how its scripts are written.
/// </summary>
internal static class AccessPolicy
{
    /// <summary>Gets the policy, or null when the widget asks for access to everything (<c>origin="*"</c>).</summary>
    public static string? Build(IEnumerable<AccessRequest> requests)
    {
        var sources = new List<string>();
        foreach (var request in requests)
        {
            if (request.Origin.Trim() == "*")
                return null;
            if (!OriginNormalizer.TryNormalize(request.Origin, out var origin))
                continue;

            Add(sources, origin);
            var uri = new Uri(origin);
            if (request.Subdomains && uri.HostNameType == UriHostNameType.Dns)
            {
                Add(sources, origin.Replace("://" + uri.Host, "://*." + uri.Host, StringComparison.Ordinal));
            }
        }

        var o = sources.Count == 0 ? string.Empty : " " + string.Join(' ', sources);
        return $"default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval'{o}; style-src 'self' 'unsafe-inline'{o}; "
            + $"img-src 'self' data: blob:{o}; font-src 'self' data:{o}; media-src 'self' data: blob:{o}; connect-src 'self'{o}; "
            + $"frame-src 'self'{o}; worker-src 'self' blob:; object-src 'none'; base-uri 'self'; form-action 'self'{o}";
    }

    private static void Add(List<string> sources, string source)
    {
        if (!sources.Contains(source, StringComparer.Ordinal))
            sources.Add(source);
    }
}
