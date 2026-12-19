// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Model;

/// <summary>
/// A widget as described by its <c>config.xml</c> manifest.
/// See <see href="https://www.w3.org/TR/widgets/"/>.
/// </summary>
public class Widget : Entity
{
    /// <summary>Gets or sets the widget identifier (an IRI) from the manifest.</summary>
    public string WidgetId { get; set; } = string.Empty;

    /// <summary>Gets or sets the file-system and URL safe name derived from <see cref="WidgetId"/>.</summary>
    public string Slug { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public int? Height { get; set; }

    public int? Width { get; set; }

    public List<string> ViewModes { get; set; } = [];

    public string DefaultLocale { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which revision of the widget is live: a new one for every deploy and rollback, in the version id
    /// format, so an archived version's id is the revision it had. Empty for widgets deployed before revisions.
    /// </summary>
    public string Revision { get; set; } = string.Empty;

    /// <summary>Gets or sets when this version of the widget was deployed (UTC).</summary>
    public DateTimeOffset DeployedAt { get; set; }

    public Author? Author { get; set; }

    public List<Name> Names { get; set; } = [];

    public List<Description> Descriptions { get; set; } = [];

    public List<Icon> Icons { get; set; } = [];

    public List<Content> Contents { get; set; } = [];

    public List<Preference> Preferences { get; set; } = [];

    public List<FeatureRequest> Features { get; set; } = [];

    public List<License> Licenses { get; set; } = [];

    public List<AccessRequest> AccessRequests { get; set; } = [];
}
