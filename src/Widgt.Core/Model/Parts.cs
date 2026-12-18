// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Model;

/// <summary>A Widget Access Request Policy (WARP) element. See <see href="https://www.w3.org/TR/widgets-access/"/>.</summary>
public class AccessRequest : WidgetPart
{
    public string Origin { get; set; } = string.Empty;

    public bool Subdomains { get; set; }
}

/// <summary>The <c>author</c> element.</summary>
public class Author : WidgetPart
{
    public string HRef { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Contents { get; set; } = string.Empty;
}

/// <summary>The <c>content</c> element: the start file of the widget.</summary>
public class Content : LocalizedWidgetPart
{
    public string Src { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public string Encoding { get; set; } = string.Empty;
}

/// <summary>The <c>description</c> element.</summary>
public class Description : LocalizedWidgetPart
{
    public string Text { get; set; } = string.Empty;
}

/// <summary>The <c>icon</c> element.</summary>
public class Icon : LocalizedWidgetPart
{
    public string Src { get; set; } = string.Empty;
}

/// <summary>The <c>license</c> element.</summary>
public class License : LocalizedWidgetPart
{
    public string HRef { get; set; } = string.Empty;

    public string Contents { get; set; } = string.Empty;
}

/// <summary>The <c>name</c> element.</summary>
public class Name : LocalizedWidgetPart
{
    public string Short { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}

/// <summary>The <c>preference</c> element.</summary>
public class Preference : LocalizedWidgetPart
{
    public string Name { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public bool Readonly { get; set; }
}

/// <summary>The <c>feature</c> element: a request for a server-registered feature.</summary>
public class FeatureRequest : LocalizedWidgetPart
{
    public string Name { get; set; } = string.Empty;

    public bool Required { get; set; } = true;

    public List<FeatureParameter> Parameters { get; set; } = [];
}

/// <summary>A <c>param</c> element inside a <c>feature</c> element.</summary>
public class FeatureParameter : Entity
{
    public FeatureRequest? Feature { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}
