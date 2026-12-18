// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Features;

/// <summary>The kinds of resource a feature can contribute.</summary>
public enum FeatureIncludeType
{
    /// <summary>A script injected into the widget start file.</summary>
    Script,

    /// <summary>A stylesheet injected into the widget start file.</summary>
    Stylesheet,

    /// <summary>A server side script run for requests under a path inside the widget.</summary>
    Middleware,
}

/// <summary>A resource contributed by a feature.</summary>
/// <param name="Type">What kind of resource it is.</param>
/// <param name="Src">The file, relative to the feature directory.</param>
/// <param name="MiddlewarePath">For middleware, the path inside the widget that the script handles.</param>
public sealed record FeatureInclude(FeatureIncludeType Type, string Src, string MiddlewarePath = "");

/// <summary>A feature registered on the server through a <c>feature.xml</c> file.</summary>
/// <param name="Id">The feature name that widgets request.</param>
/// <param name="Directory">The absolute directory holding the feature files.</param>
/// <param name="ManifestPath">The absolute path of <c>feature.xml</c>.</param>
/// <param name="ManifestLastWriteUtc">The manifest timestamp when it was loaded, used to detect changes.</param>
/// <param name="Includes">The resources the feature contributes, in document order.</param>
public sealed record FeatureDefinition(
    string Id,
    string Directory,
    string ManifestPath,
    DateTime ManifestLastWriteUtc,
    IReadOnlyList<FeatureInclude> Includes
);

/// <summary>Looks up server registered features.</summary>
public interface IFeatureCatalog
{
    /// <summary>Finds a feature by its (case insensitive) name.</summary>
    bool TryGetFeature(string featureId, out FeatureDefinition feature);

    /// <summary>Gets every feature currently registered.</summary>
    IReadOnlyCollection<FeatureDefinition> GetAll();
}
