// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Model;

/// <summary>A deployed widget together with where its files live on disk.</summary>
/// <param name="Widget">The parsed manifest.</param>
/// <param name="RootDirectory">The absolute path of the directory holding the unpacked widget.</param>
public sealed record WidgetModel(Widget Widget, string RootDirectory)
{
    /// <summary>Gets the URL and file-system safe name of the widget.</summary>
    public string Slug => Widget.Slug;
}
