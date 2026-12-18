// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Model;

/// <summary>Base type for every persisted part of a widget manifest.</summary>
public abstract class Entity
{
    /// <summary>Gets or sets the database key.</summary>
    public long Id { get; set; }
}

/// <summary>A manifest element that may carry an <c>xml:lang</c> attribute.</summary>
public interface ILanguageAware
{
    /// <summary>Gets or sets the language tag, or an empty string when the element is not localized.</summary>
    string Language { get; set; }
}

/// <summary>Base type for an element owned by a widget.</summary>
public abstract class WidgetPart : Entity
{
    /// <summary>Gets or sets the owning widget.</summary>
    public Widget? Widget { get; set; }
}

/// <summary>Base type for a localizable element owned by a widget.</summary>
public abstract class LocalizedWidgetPart : WidgetPart, ILanguageAware
{
    /// <inheritdoc />
    public string Language { get; set; } = string.Empty;
}
