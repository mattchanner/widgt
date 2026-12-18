// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Widgt.Core.Model;
using Widgt.Core.Storage;

namespace Widgt.Core.Deployment;

/// <summary>
/// An in-memory index of the deployed widgets, so that serving a widget file never touches the database.
/// It is loaded once at start up and kept current by <see cref="IWidgetDeployer"/>.
/// </summary>
public interface IWidgetRegistry
{
    /// <summary>Gets every deployed widget.</summary>
    IReadOnlyCollection<WidgetModel> GetAll();

    /// <summary>Finds a deployed widget by its slug.</summary>
    bool TryGet(string slug, out WidgetModel widget);

    /// <summary>Loads the registry from the repository, skipping widgets whose files are missing.</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds or replaces a widget.</summary>
    void Set(WidgetModel widget);

    /// <summary>Removes a widget.</summary>
    bool Remove(string slug);
}

/// <summary>The default <see cref="IWidgetRegistry"/>.</summary>
public sealed partial class WidgetRegistry(
    IWidgetRepository repository,
    WidgetStore store,
    ILogger<WidgetRegistry> logger
) : IWidgetRegistry
{
    private readonly ConcurrentDictionary<string, WidgetModel> widgets = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlyCollection<WidgetModel> GetAll() =>
        [.. widgets.Values.OrderBy(w => w.Slug, StringComparer.Ordinal)];

    /// <inheritdoc />
    public bool TryGet(string slug, out WidgetModel widget) => widgets.TryGetValue(slug, out widget!);

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        widgets.Clear();

        foreach (var widget in await repository.GetAllAsync(cancellationToken))
        {
            var root = store.LiveDirectory(widget.Slug);
            if (!Directory.Exists(root))
            {
                LogMissingFiles(widget.WidgetId, root);
                continue;
            }

            widgets[widget.Slug] = new WidgetModel(widget, root);
        }

        LogLoaded(widgets.Count);
    }

    /// <inheritdoc />
    public void Set(WidgetModel widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        widgets[widget.Slug] = widget;
    }

    /// <inheritdoc />
    public bool Remove(string slug) => widgets.TryRemove(slug, out _);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Widget {WidgetId} is in the database but its files are missing from {Directory}; it will not be served"
    )]
    private partial void LogMissingFiles(string widgetId, string directory);

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded {Count} deployed widget(s)")]
    private partial void LogLoaded(int count);
}
