// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.Http;
using Widgt.Core.Features;
using Widgt.Core.Model;

namespace Widgt.AspNetCore.Scripting;

/// <summary>Everything a server side feature script needs to handle a request.</summary>
/// <param name="Widget">The widget the request was made to.</param>
/// <param name="Feature">The feature providing the script.</param>
/// <param name="Include">The middleware include that matched.</param>
/// <param name="ScriptPath">The absolute path of the script, already checked to be inside the feature directory.</param>
/// <param name="Parameters">The parameters the widget passed to the feature in its manifest.</param>
/// <param name="Path">The path inside the widget, for example <c>api/items</c>, without any <c>locales/{lang}/</c> prefix.</param>
public sealed record ServerFeatureInvocation(
    WidgetModel Widget,
    FeatureDefinition Feature,
    FeatureInclude Include,
    string ScriptPath,
    IReadOnlyDictionary<string, string> Parameters,
    string Path
);

/// <summary>
/// Runs server side feature scripts (<c>&lt;middleware&gt;</c> includes). None is registered by default, so server side
/// scripting is off unless a host opts in, for example with <c>AddWidgtSmolt()</c>.
/// </summary>
public interface IServerFeatureHandler
{
    /// <summary>Returns true when this handler runs scripts like <paramref name="scriptPath"/> (normally decided by extension).</summary>
    bool CanHandle(string scriptPath);

    /// <summary>Runs the script. Returns true when it produced the response.</summary>
    Task<bool> HandleAsync(HttpContext context, ServerFeatureInvocation invocation);
}
