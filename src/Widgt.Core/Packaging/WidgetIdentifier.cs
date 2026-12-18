// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Security.Cryptography;
using System.Text;

namespace Widgt.Core.Packaging;

/// <summary>Validates widget identifiers and derives the safe slug used for URLs and directory names.</summary>
public static class WidgetIdentifier
{
    public const int MaxIdLength = 2048;
    public const int MaxSlugLength = 80;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "con",
        "prn",
        "aux",
        "nul",
        "com1",
        "com2",
        "com3",
        "com4",
        "com5",
        "com6",
        "com7",
        "com8",
        "com9",
        "lpt1",
        "lpt2",
        "lpt3",
        "lpt4",
        "lpt5",
        "lpt6",
        "lpt7",
        "lpt8",
        "lpt9",
    };

    /// <summary>Returns the reasons why <paramref name="id"/> is not an acceptable widget identifier (empty when valid).</summary>
    public static IReadOnlyList<string> Validate(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return ["The widget element must have a non-empty id attribute."];
        }

        var errors = new List<string>();
        if (id.Length > MaxIdLength)
            errors.Add($"The widget id must be at most {MaxIdLength} characters long.");
        if (id.Any(char.IsControl))
            errors.Add("The widget id must not contain control characters.");

        // Uri also accepts bare file system paths ("C:\\x", "/x", "\\\\server\\x") as implicit file URIs; those are not IRIs.
        // A one letter scheme is a drive letter ("C:/x"), which Linux would otherwise accept as scheme "c".
        var isIri =
            Uri.TryCreate(id, UriKind.Absolute, out var uri)
            && uri.Scheme.Length > 1
            && (!uri.IsFile || id.StartsWith("file:", StringComparison.OrdinalIgnoreCase));
        if (!isIri)
            errors.Add($"The widget id \"{Truncate(id)}\" is not an absolute IRI.");
        return errors;
    }

    /// <summary>
    /// Creates a lower case slug made only of <c>[a-z0-9-]</c> from a widget id, for example
    /// <c>http://example.com/widgets/Hello</c> becomes <c>example-com-widgets-hello</c>. Long ids are truncated
    /// and suffixed with a hash so that the slug stays unique.
    /// </summary>
    public static string CreateSlug(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);

        var withoutScheme = id;
        var schemeEnd = id.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd > 0)
            withoutScheme = id[(schemeEnd + 3)..];

        var builder = new StringBuilder(withoutScheme.Length);
        foreach (var c in withoutScheme.ToLowerInvariant())
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                builder.Append(c);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');

        if (slug.Length == 0)
            return "widget-" + Hash(id);
        if (slug.Length > MaxSlugLength)
            slug = slug[..(MaxSlugLength - 13)].TrimEnd('-') + "-" + Hash(id);
        if (WindowsReservedNames.Contains(slug))
            slug += "-widget";

        return slug;
    }

    private static string Hash(string id) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..12];

    private static string Truncate(string value) => value.Length <= 100 ? value : value[..100] + "...";
}
