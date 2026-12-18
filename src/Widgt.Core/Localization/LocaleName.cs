// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Globalization;
using System.Text.RegularExpressions;

namespace Widgt.Core.Localization;

/// <summary>A normalised (lower case, hyphen delimited) language tag such as <c>en-gb</c>.</summary>
public sealed partial class LocaleName : IEquatable<LocaleName>
{
    private const char Delimiter = '-';

    /// <summary>Creates a locale name. The value is normalised but not validated; see <see cref="TryParse"/>.</summary>
    /// <param name="localeString">The language tag.</param>
    public LocaleName(string localeString)
    {
        ArgumentException.ThrowIfNullOrEmpty(localeString);
        Value = localeString.Replace('_', Delimiter).ToLowerInvariant();
    }

    /// <summary>Gets the normalised tag.</summary>
    public string Value { get; }

    /// <summary>Gets a value indicating whether the tag is a well formed BCP 47 style tag, and so safe to use as a folder name.</summary>
    public bool IsWellFormed => WellFormedTag().IsMatch(Value);

    public static implicit operator LocaleName(string localeNameString) => new(localeNameString);

    public static bool operator ==(LocaleName? left, LocaleName? right) =>
        left is null ? right is null : left.Equals(right);

    public static bool operator !=(LocaleName? left, LocaleName? right) => !(left == right);

    /// <summary>Parses a strictly well formed language tag.</summary>
    public static bool TryParse(string? value, out LocaleName? locale)
    {
        locale = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var candidate = new LocaleName(value.Trim());
        if (!candidate.IsWellFormed)
            return false;

        locale = candidate;
        return true;
    }

    /// <summary>
    /// Parses an HTTP <c>Accept-Language</c> header into well formed locales, highest quality first.
    /// Wildcards, malformed tags and tags with a quality of zero are dropped.
    /// </summary>
    public static IReadOnlyList<LocaleName> ParseLanguageHeader(string? acceptLanguageHeader)
    {
        if (string.IsNullOrWhiteSpace(acceptLanguageHeader))
            return [];

        var parsed = new List<(LocaleName Locale, double Quality, int Order)>();
        var order = 0;

        foreach (
            var part in acceptLanguageHeader.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            var pieces = part.Split(';', StringSplitOptions.TrimEntries);
            var quality = 1.0;

            foreach (var parameter in pieces.Skip(1))
            {
                if (
                    parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(parameter.AsSpan(2), NumberStyles.Float, CultureInfo.InvariantCulture, out var q)
                )
                {
                    quality = q;
                }
            }

            if (quality <= 0 || pieces[0] == "*")
                continue;
            if (TryParse(pieces[0], out var locale))
                parsed.Add((locale!, quality, order++));
        }

        return parsed.OrderByDescending(p => p.Quality).ThenBy(p => p.Order).Select(p => p.Locale).Distinct().ToList();
    }

    /// <summary>Returns true when both tags are identical (case insensitive).</summary>
    public bool ExactlyMatches(LocaleName localeName) => Equals(localeName);

    /// <summary>
    /// Returns true when <paramref name="localeName"/> is a bare language (no region) that prefixes this locale,
    /// for example <c>en</c> partially matches <c>en-gb</c>.
    /// </summary>
    public bool PartiallyMatches(LocaleName localeName)
    {
        ArgumentNullException.ThrowIfNull(localeName);
        var other = localeName.Value;
        return other.Length < Value.Length
            && !other.Contains(Delimiter)
            && Value.StartsWith(other + Delimiter, StringComparison.Ordinal);
    }

    public bool Equals(LocaleName? other) =>
        other is not null && string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is LocaleName other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public override string ToString() => Value;

    [GeneratedRegex("^[a-z]{1,8}(-[a-z0-9]{1,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex WellFormedTag();
}
