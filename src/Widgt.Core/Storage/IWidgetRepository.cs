// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using Widgt.Core.Model;

namespace Widgt.Core.Storage;

/// <summary>Persists the manifests of deployed widgets.</summary>
public interface IWidgetRepository
{
    /// <summary>Gets every deployed widget with all of its manifest data.</summary>
    Task<IReadOnlyList<Widget>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Finds a widget by its slug.</summary>
    Task<Widget?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Inserts a widget, replacing any widget with the same slug.</summary>
    Task UpsertAsync(Widget widget, CancellationToken cancellationToken = default);

    /// <summary>Deletes a widget by its slug, returning false when there was nothing to delete.</summary>
    Task<bool> DeleteAsync(string slug, CancellationToken cancellationToken = default);
}

/// <summary>A thread safe repository that keeps widgets in memory only. Useful for tests and throwaway hosts.</summary>
public sealed class InMemoryWidgetRepository : IWidgetRepository
{
    private readonly ConcurrentDictionary<string, Widget> store = new(StringComparer.Ordinal);

    public InMemoryWidgetRepository(IEnumerable<Widget>? existing = null)
    {
        foreach (var widget in existing ?? [])
        {
            store[widget.Slug] = widget;
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Widget>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Widget>>([.. store.Values]);

    /// <inheritdoc />
    public Task<Widget?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
        Task.FromResult(store.GetValueOrDefault(slug));

    /// <inheritdoc />
    public Task UpsertAsync(Widget widget, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(widget);
        store[widget.Slug] = widget;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(string slug, CancellationToken cancellationToken = default) =>
        Task.FromResult(store.TryRemove(slug, out _));
}
