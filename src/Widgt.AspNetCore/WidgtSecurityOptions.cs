// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.AspNetCore;

/// <summary>Security settings, bound from the <c>Widgt:Security</c> configuration section.</summary>
public sealed class WidgtSecurityOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Widgt:Security";

    /// <summary>The name of the CORS policy registered by <c>AddWidgt</c>.</summary>
    public const string CorsPolicyName = "Widgt";

    /// <summary>The name of the authorization policy protecting the management endpoints.</summary>
    public const string ManagementPolicyName = "WidgtManagement";

    /// <summary>
    /// Gets or sets the API keys accepted in the <c>X-Api-Key</c> header for deploying, removing and rolling back
    /// widgets. When empty, and <see cref="AllowAnonymousManagement"/> is false, management is disabled.
    /// </summary>
    public List<string> ApiKeys { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether anyone may deploy and remove widgets without a key.
    /// Only ever enable this for local development.
    /// </summary>
    public bool AllowAnonymousManagement { get; set; }

    /// <summary>Gets or sets the origins allowed to call the API and hub from a browser. Empty means same origin only.</summary>
    public List<string> CorsOrigins { get; set; } = [];

    /// <summary>
    /// Gets or sets a Content-Security-Policy header added to every widget file, for example
    /// <c>sandbox allow-scripts allow-forms</c>. Empty adds none. See <see href="https://mattchanner.github.io/widgt/docs/guide/hosting-untrusted-widgets.html">Hosting untrusted widgets</see>.
    /// </summary>
    public string? WidgetContentSecurityPolicy { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each widget may load from and connect to only its own server and the
    /// origins it declares with <c>&lt;access origin&gt;</c>, enforced with a Content-Security-Policy header. Sent
    /// alongside <see cref="WidgetContentSecurityPolicy"/>; a widget declaring <c>origin="*"</c> is not limited. Off by
    /// default so existing widgets keep working. See <see href="https://mattchanner.github.io/widgt/docs/guide/hosting-untrusted-widgets.html#limit-where-widgets-connect">Limit where widgets connect</see>.
    /// </summary>
    public bool EnforceAccessRequests { get; set; }
}
