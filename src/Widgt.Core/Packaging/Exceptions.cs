// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Packaging;

/// <summary>Thrown when an uploaded widget package is not acceptable. <see cref="Errors"/> lists every problem found.</summary>
public class WidgetPackageException : Exception
{
    public WidgetPackageException(string message)
        : this([message])
    {
    }

    public WidgetPackageException(IReadOnlyList<string> errors, Exception? inner = null)
        : base(errors.Count == 1 ? errors[0] : $"The widget package is invalid: {string.Join(" ", errors)}", inner)
    {
        Errors = errors;
    }

    public WidgetPackageException(string message, Exception inner)
        : this([message], inner)
    {
    }

    /// <summary>Gets every problem found with the package.</summary>
    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Thrown when the manifest (<c>config.xml</c>) cannot be parsed.</summary>
public class ConfigFileParseException : WidgetPackageException
{
    public ConfigFileParseException(string message)
        : base(message)
    {
    }

    public ConfigFileParseException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>Thrown when a package exceeds one of the configured <see cref="PackageLimits"/>.</summary>
public class PackageTooLargeException(string message) : WidgetPackageException(message);

/// <summary>Thrown when a different widget already owns the slug a new widget would use.</summary>
public class WidgetConflictException(string message) : Exception(message);
