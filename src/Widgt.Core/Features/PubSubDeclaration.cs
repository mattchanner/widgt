// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Widgt.Core.Model;

namespace Widgt.Core.Features;

/// <summary>
/// The topics a widget says, in <c>config.xml</c>, that it publishes and subscribes to:
/// <c>&lt;param name="publishes" value="…"/&gt;</c> and <c>&lt;param name="subscribes" value="…"/&gt;</c> on its
/// pub/sub feature. A widget that declares neither is unrestricted; declaring either restricts both directions.
/// </summary>
/// <param name="Publishes">The valid patterns the widget may publish to.</param>
/// <param name="Subscribes">The valid patterns the widget may subscribe to.</param>
/// <param name="Restricted">Whether the declarations are enforced.</param>
public sealed record PubSubDeclaration(
    IReadOnlyList<string> Publishes,
    IReadOnlyList<string> Subscribes,
    bool Restricted
)
{
    /// <summary>The name of the pub/sub feature.</summary>
    public const string FeatureName = "http://widgt.com/pubsub";

    /// <summary>The parameter that lists what a widget publishes.</summary>
    public const string PublishesParameter = "publishes";

    /// <summary>The parameter that lists what a widget subscribes to.</summary>
    public const string SubscribesParameter = "subscribes";

    /// <summary>The declarations of a widget, or null when it doesn't request the pub/sub feature.</summary>
    public static PubSubDeclaration? From(Widget widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        var features = widget.Features.Where(f => f.Name == FeatureName).ToList();
        if (features.Count == 0)
            return null;

        var parameters = features.SelectMany(f => f.Parameters).ToList();
        return new PubSubDeclaration(
            Patterns(parameters, PublishesParameter).Where(IsValidPattern).Distinct().ToArray(),
            Patterns(parameters, SubscribesParameter).Where(IsValidPattern).Distinct().ToArray(),
            parameters.Any(p => p.Name is PublishesParameter or SubscribesParameter)
        );
    }

    /// <summary>Each pattern named in the <paramref name="parameter"/> params, valid or not.</summary>
    internal static IEnumerable<string> Patterns(IEnumerable<FeatureParameter> parameters, string parameter) =>
        parameters
            .Where(p => p.Name == parameter)
            .SelectMany(p => p.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>True for an exact topic, <c>prefix.*</c> or <c>*</c>.</summary>
    public static bool IsValidPattern(string pattern)
    {
        if (string.IsNullOrEmpty(pattern) || pattern.Any(char.IsWhiteSpace))
            return false;
        if (pattern == "*")
            return true;
        if (pattern.EndsWith(".*", StringComparison.Ordinal))
            return pattern.Length > 2 && !pattern[..^2].Contains('*');
        return !pattern.Contains('*');
    }

    /// <summary>Whether the widget may publish to <paramref name="topic"/>.</summary>
    public bool CanPublish(string topic) => !Restricted || Publishes.Any(p => Covers(p, topic));

    /// <summary>Whether the widget may subscribe to <paramref name="topic"/>, which may itself be a pattern.</summary>
    public bool CanSubscribe(string topic) => !Restricted || Subscribes.Any(p => Covers(p, topic));

    /// <summary>Whether every topic <paramref name="topic"/> can match is matched by <paramref name="pattern"/>.</summary>
    private static bool Covers(string pattern, string topic)
    {
        if (pattern == "*")
            return true;
        if (topic == "*")
            return false;
        if (pattern.EndsWith(".*", StringComparison.Ordinal))
        {
            var prefix = pattern[..^1];
            var subject = topic.EndsWith(".*", StringComparison.Ordinal) ? topic[..^1] : topic;
            return subject.StartsWith(prefix, StringComparison.Ordinal);
        }
        return pattern == topic;
    }
}
