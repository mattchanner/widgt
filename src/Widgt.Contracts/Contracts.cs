// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.ComponentModel;

namespace Widgt.Contracts;

/// <summary>A deployed widget, localized to the language of the request.</summary>
/// <param name="Id">The widget identifier (an IRI) from its manifest.</param>
/// <param name="Slug">The URL safe name used in API routes and widget URLs.</param>
/// <param name="Name">The localized name.</param>
/// <param name="Description">The localized description.</param>
/// <param name="Version">The version from the manifest.</param>
/// <param name="Width">The preferred width in pixels.</param>
/// <param name="Height">The preferred height in pixels.</param>
/// <param name="StartFilePath">The server relative path of the localized start file.</param>
/// <param name="IconPath">The server relative path of the localized icon.</param>
/// <param name="DeployedAt">When this version was deployed.</param>
/// <param name="Revision">Which revision of the widget is live; a new one for every deploy and rollback.</param>
/// <param name="PubSub">The topics the widget declares, or null when it doesn't use pub/sub.</param>
public sealed record WidgetDto(
    [property: Description("The widget identifier (an IRI) from its manifest")] string Id,
    [property: Description("The URL safe name used in API routes and widget URLs")] string Slug,
    [property: Description("The localized name of the widget")] string? Name,
    [property: Description("The localized description of the widget")] string? Description,
    [property: Description("The version from the manifest")] string? Version,
    [property: Description("The preferred width of the widget when rendered")] int? Width,
    [property: Description("The preferred height of the widget when rendered")] int? Height,
    [property: Description("The server relative path of the localized start file")] string? StartFilePath,
    [property: Description("The server relative path of the localized icon")] string? IconPath,
    [property: Description("When this version was deployed")] DateTimeOffset DeployedAt,
    [property: Description("Which revision of the widget is live; a new one for every deploy and rollback")]
        string? Revision = null,
    [property: Description("The pub/sub topics the widget declares, or null when it doesn't use pub/sub")]
        PubSubDeclarationDto? PubSub = null
);

/// <summary>The pub/sub topics a widget declares in its manifest.</summary>
/// <param name="Publishes">The patterns the widget may publish to.</param>
/// <param name="Subscribes">The patterns the widget may subscribe to.</param>
/// <param name="Restricted">False when the widget declares no topics, so it may use any.</param>
public sealed record PubSubDeclarationDto(
    [property: Description("The topic patterns the widget may publish to")] IReadOnlyList<string> Publishes,
    [property: Description("The topic patterns the widget may subscribe to")] IReadOnlyList<string> Subscribes,
    [property: Description("False when the widget declares no topics, so it may use any")] bool Restricted
);

/// <summary>The result of deploying a widget package.</summary>
/// <param name="Widget">The deployed widget.</param>
/// <param name="Warnings">Problems with the package that did not prevent deployment.</param>
/// <param name="ReplacedVersionId">When an earlier version was replaced, the id to roll back to.</param>
public sealed record DeploymentResultDto(WidgetDto Widget, IReadOnlyList<string> Warnings, string? ReplacedVersionId);

/// <summary>An archived version of a widget that can be rolled back to.</summary>
public sealed record WidgetVersionDto(string VersionId, DateTimeOffset ArchivedAt, string Version);

/// <summary>The methods the server calls on clients connected to the Widgt hub.</summary>
public interface IWidgtHubClient
{
    /// <summary>A widget was deployed, redeployed or rolled back.</summary>
    Task WidgetDeployed(string widgetId, string slug);

    /// <summary>A widget was removed.</summary>
    Task WidgetUndeployed(string widgetId, string slug);
}

/// <summary>Well known names shared by server and clients.</summary>
public static class WidgtProtocol
{
    /// <summary>The default path of the SignalR hub.</summary>
    public const string DefaultHubPath = "/hubs/widgt";

    /// <summary>The default path of the REST API.</summary>
    public const string DefaultApiPath = "/api/widgt";

    /// <summary>The header carrying the management API key.</summary>
    public const string ApiKeyHeader = "X-Api-Key";

    /// <summary>The hub method name for <see cref="IWidgtHubClient.WidgetDeployed"/>.</summary>
    public const string WidgetDeployed = nameof(IWidgtHubClient.WidgetDeployed);

    /// <summary>The hub method name for <see cref="IWidgtHubClient.WidgetUndeployed"/>.</summary>
    public const string WidgetUndeployed = nameof(IWidgtHubClient.WidgetUndeployed);

    /// <summary>The name of the feature that lets widgets publish and subscribe to messages.</summary>
    public const string PubSubFeature = "http://widgt.com/pubsub";

    /// <summary>
    /// The path, under the widget path prefix, of the pub/sub broker script for pages that host widgets. With the
    /// default prefix it is <c>/widgt/_host/pubsub.js</c>. No widget slug can start with an underscore.
    /// </summary>
    public const string PubSubHostScript = "_host/pubsub.js";

    /// <summary>
    /// The path, under the widget path prefix, of the <c>&lt;widgt-widget&gt;</c> custom element host pages load. With the
    /// default prefix it is <c>/widgt/_host/widgt-widget.js</c>.
    /// </summary>
    public const string HostComponentScript = "_host/widgt-widget.js";

    /// <summary>The path, under the widget path prefix, of the SignalR browser client the host component uses.</summary>
    public const string SignalRScript = "_host/signalr.min.js";

    /// <summary>
    /// The path, under the widget path prefix, of the script that gives every widget page its W3C <c>window.widget</c>
    /// object. With the default prefix it is <c>/widgt/_runtime/widget.js</c>.
    /// </summary>
    public const string WidgetRuntimeScript = "_runtime/widget.js";
}
