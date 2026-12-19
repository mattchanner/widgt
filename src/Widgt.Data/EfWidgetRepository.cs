// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.EntityFrameworkCore;
using Widgt.Core.Model;
using Widgt.Core.Storage;

namespace Widgt.Data;

/// <summary>An <see cref="IWidgetRepository"/> backed by Entity Framework Core. Each call uses its own short lived context.</summary>
public sealed class EfWidgetRepository(IDbContextFactory<WidgtDbContext> contextFactory) : IWidgetRepository
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<Widget>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await WithEverything(db.Widgets).ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Widget?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await WithEverything(db.Widgets).FirstOrDefaultAsync(w => w.Slug == slug, cancellationToken);
    }

    /// <inheritdoc />
    public async Task UpsertAsync(Widget widget, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(widget);

        // Another instance can save the same widget between our read and our write: its row is then already gone
        // (a concurrency error) or already there (a unique key error). Saving again over it makes the last save win.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await UpsertOnceAsync(widget, cancellationToken);
                return;
            }
            catch (DbUpdateException) when (attempt < MaxUpsertAttempts)
            {
                await Task.Delay(Random.Shared.Next(10, 50 * attempt), cancellationToken);
            }
        }
    }

    private const int MaxUpsertAttempts = 5;

    private async Task UpsertOnceAsync(Widget widget, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var existing = await WithEverything(db.Widgets.AsTracking())
            .Where(w => w.Slug == widget.Slug || w.WidgetId == widget.WidgetId)
            .ToListAsync(cancellationToken);

        if (existing.Count > 0)
        {
            db.Widgets.RemoveRange(existing);
            await db.SaveChangesAsync(cancellationToken);
        }

        ResetKeys(widget);
        db.Widgets.Add(widget);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string slug, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var existing = await WithEverything(db.Widgets.AsTracking())
            .FirstOrDefaultAsync(w => w.Slug == slug, cancellationToken);
        if (existing is null)
            return false;

        db.Widgets.Remove(existing);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Loads the whole manifest. Collections are ordered by key because the W3C localization rules pick the
    /// <em>first</em> matching element, so document order must survive the round trip.
    /// </summary>
    private static IQueryable<Widget> WithEverything(IQueryable<Widget> widgets) =>
        widgets
            .Include(w => w.Author)
            .Include(w => w.AccessRequests.OrderBy(x => x.Id))
            .Include(w => w.Contents.OrderBy(x => x.Id))
            .Include(w => w.Descriptions.OrderBy(x => x.Id))
            .Include(w => w.Icons.OrderBy(x => x.Id))
            .Include(w => w.Licenses.OrderBy(x => x.Id))
            .Include(w => w.Names.OrderBy(x => x.Id))
            .Include(w => w.Preferences.OrderBy(x => x.Id))
            .Include(w => w.Features.OrderBy(x => x.Id))
                .ThenInclude(f => f.Parameters.OrderBy(x => x.Id))
            .AsSplitQuery();

    /// <summary>Clears database keys so a manifest object graph can be inserted as new rows.</summary>
    private static void ResetKeys(Widget widget)
    {
        widget.Id = 0;
        if (widget.Author is not null)
            widget.Author.Id = 0;

        IEnumerable<Entity> parts =
        [
            .. widget.AccessRequests,
            .. widget.Contents,
            .. widget.Descriptions,
            .. widget.Icons,
            .. widget.Licenses,
            .. widget.Names,
            .. widget.Preferences,
            .. widget.Features,
            .. widget.Features.SelectMany(f => f.Parameters),
        ];

        foreach (var part in parts)
            part.Id = 0;
    }
}
