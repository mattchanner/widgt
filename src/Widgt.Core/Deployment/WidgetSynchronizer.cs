// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.Core.Model;
using Widgt.Core.Storage;

namespace Widgt.Core.Deployment;

/// <summary>
/// Makes this instance's live files and registry match the database, fetching revisions from the shared archive.
/// It always reads the database, never trusting a change message alone, so instances converge on what the database
/// holds whatever order messages arrive in. Without a shared archive it does nothing.
/// </summary>
public sealed partial class WidgetSynchronizer(
    WidgetStore store,
    IWidgetRegistry registry,
    IWidgetRepository repository,
    IWidgetArchive archive,
    IOptions<WidgtOptions> options,
    ILogger<WidgetSynchronizer> logger,
    DeploymentGate? gate = null,
    IEnumerable<IWidgetLifecycleListener>? listeners = null
)
{
    private readonly IReadOnlyList<IWidgetLifecycleListener> listeners = [.. listeners ?? []];

    private readonly SemaphoreSlim semaphore = (gate ?? new DeploymentGate()).Semaphore;

    /// <summary>Brings one widget level with the database. Failures are logged; the old files stay live.</summary>
    public async Task SyncAsync(string slug, CancellationToken cancellationToken)
    {
        if (!archive.IsShared || !WidgetStore.IsValidSlug(slug))
            return;

        await semaphore.WaitAsync(cancellationToken);
        try
        {
            await SyncLockedAsync(slug, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogSyncFailed(ex, slug);
        }
        finally
        {
            semaphore.Release();
        }
    }

    /// <summary>Brings every widget level: those in the database and those this instance has.</summary>
    public async Task SyncAllAsync(CancellationToken cancellationToken)
    {
        if (!archive.IsShared)
            return;

        var slugs = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var widget in await repository.GetAllAsync(cancellationToken))
                slugs.Add(widget.Slug);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The database is away: try again at the next message or reconcile, and keep serving what we have.
            LogSyncAllFailed(ex);
            return;
        }
        foreach (var model in registry.GetAll())
            slugs.Add(model.Slug);
        foreach (var slug in store.LocalSlugs())
            slugs.Add(slug);

        foreach (var slug in slugs)
            await SyncAsync(slug, cancellationToken);
    }

    private async Task SyncLockedAsync(string slug, CancellationToken cancellationToken)
    {
        var wanted = await repository.FindBySlugAsync(slug, cancellationToken);
        var live = store.LiveDirectory(slug);

        if (wanted is null)
        {
            // Files with no revision marker were deployed before this instance shared a database (or by hand):
            // they were never in the shared database, so their absence from it says nothing. Keep them.
            if (store.ReadLocalRevision(slug) is null)
            {
                if (Directory.Exists(live))
                    LogKeptUnshared(slug);
                return;
            }

            registry.TryGet(slug, out var removed);
            if (registry.Remove(slug) || Directory.Exists(live))
                LogRemoved(slug);
            var trash = store.NewStagingPath();
            if (Directory.Exists(live))
                WidgetStore.MoveDirectory(live, trash);
            WidgetStore.DeleteQuietly(trash);
            WidgetStore.DeleteQuietly(store.VersionsDirectory(slug));
            store.DeleteLocalRevision(slug);
            if (removed is not null)
                await NotifyAsync(l => l.OnUndeployedAsync(removed, cancellationToken));
            return;
        }

        // Deployed before revisions: whatever is on disk is all there is.
        if (wanted.Revision.Length == 0)
            return;

        if (store.ReadLocalRevision(slug) == wanted.Revision && Directory.Exists(live))
        {
            if (!registry.TryGet(slug, out var current) || current.Widget.Revision != wanted.Revision)
                registry.Set(new WidgetModel(wanted, live));
            return;
        }

        var staging = store.NewStagingPath();
        var outgoing = store.NewStagingPath();
        try
        {
            await using (var zip = await archive.OpenAsync(slug, wanted.Revision, cancellationToken))
            {
                if (zip is null)
                {
                    LogMissingRevision(slug, wanted.Revision);
                    return;
                }
                await ZipFile.ExtractToDirectoryAsync(zip, staging, cancellationToken);
            }

            // The same steps as a deploy: the old files move aside, then the new ones move in.
            if (Directory.Exists(live))
                WidgetStore.MoveDirectory(live, outgoing);
            try
            {
                WidgetStore.MoveDirectory(staging, live);
            }
            catch
            {
                if (Directory.Exists(outgoing) && !Directory.Exists(live))
                    WidgetStore.MoveDirectory(outgoing, live);
                throw;
            }

            store.WriteLocalRevision(slug, wanted.Revision);
            var model = new WidgetModel(wanted, live);
            registry.Set(model);
            LogSynced(slug, wanted.Revision);
            // Only now: this instance's clients reload from this instance, which serves the new files.
            await NotifyAsync(l => l.OnDeployedAsync(model, cancellationToken));
        }
        finally
        {
            WidgetStore.DeleteQuietly(staging);
            WidgetStore.DeleteQuietly(outgoing);
        }

        var keep = options.Value.MaxRetainedVersions;
        if (keep <= 0)
            WidgetStore.DeleteQuietly(store.VersionsDirectory(slug));
        else
            store.PruneVersions(slug, keep);
    }

    private async Task NotifyAsync(Func<IWidgetLifecycleListener, Task> notify)
    {
        foreach (var listener in listeners)
        {
            try
            {
                await notify(listener);
            }
            catch (Exception ex)
            {
                LogListenerFailed(ex, listener.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Listener {Listener} failed after a sync")]
    private partial void LogListenerFailed(Exception exception, string listener);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not read the widgets from the database to check this instance; trying again later"
    )]
    private partial void LogSyncAllFailed(Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Widget {Slug} is on this instance's disk but not in the shared database; keeping it. Redeploy it to share it."
    )]
    private partial void LogKeptUnshared(string slug);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Fetched revision {Revision} of widget {Slug} from the archive"
    )]
    private partial void LogSynced(string slug, string revision);

    [LoggerMessage(Level = LogLevel.Information, Message = "Widget {Slug} was removed on another instance")]
    private partial void LogRemoved(string slug);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Revision {Revision} of widget {Slug} is not in the archive; keeping the files this instance has"
    )]
    private partial void LogMissingRevision(string slug, string revision);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not bring widget {Slug} up to date; keeping the files this instance has until the next try"
    )]
    private partial void LogSyncFailed(Exception exception, string slug);
}
