// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.Core.Features;
using Widgt.Core.Model;
using Widgt.Core.Packaging;
using Widgt.Core.Storage;

namespace Widgt.Core.Deployment;

/// <summary>The outcome of a successful deployment.</summary>
/// <param name="Widget">The deployed widget.</param>
/// <param name="Warnings">Problems that did not prevent deployment.</param>
/// <param name="ReplacedVersionId">When an earlier version was replaced, the id it was archived under.</param>
public sealed record DeploymentResult(WidgetModel Widget, IReadOnlyList<string> Warnings, string? ReplacedVersionId);

/// <summary>Told about widgets being deployed and removed, for example to notify connected clients.</summary>
public interface IWidgetLifecycleListener
{
    Task OnDeployedAsync(WidgetModel widget, CancellationToken cancellationToken);

    Task OnUndeployedAsync(WidgetModel widget, CancellationToken cancellationToken);
}

/// <summary>Deploys, removes and rolls back widgets.</summary>
public interface IWidgetDeployer
{
    /// <summary>
    /// Deploys a widget package. The package is unpacked and checked in a staging area first, so a rejected
    /// package never disturbs the widget it would have replaced.
    /// </summary>
    /// <exception cref="WidgetPackageException">The package is invalid; <see cref="WidgetPackageException.Errors"/> says why.</exception>
    /// <exception cref="PackageTooLargeException">The package exceeds a configured limit.</exception>
    /// <exception cref="WidgetConflictException">A different widget already uses the same slug.</exception>
    Task<DeploymentResult> DeployAsync(Stream package, CancellationToken cancellationToken = default);

    /// <summary>Removes a widget and all of its archived versions. Returns false when it was not deployed.</summary>
    Task<bool> UndeployAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Lists the archived versions of a widget, newest first.</summary>
    IReadOnlyList<WidgetVersion> GetVersions(string slug);

    /// <summary>
    /// Lists the archived versions of a widget, newest first: from the shared archive when there is one, so every
    /// instance lists the same versions.
    /// </summary>
    Task<IReadOnlyList<WidgetVersion>> GetVersionsAsync(string slug, CancellationToken cancellationToken = default) =>
        Task.FromResult(GetVersions(slug));

    /// <summary>
    /// Restores an archived version (the newest when <paramref name="versionId"/> is null). The version it replaces
    /// is archived in turn, so a rollback can itself be undone. Returns null when there is nothing to restore.
    /// </summary>
    Task<WidgetModel?> RollbackAsync(
        string slug,
        string? versionId = null,
        CancellationToken cancellationToken = default
    );
}

/// <summary>The default <see cref="IWidgetDeployer"/>.</summary>
public sealed partial class WidgetDeployer(
    WidgetStore store,
    IWidgetRegistry registry,
    IWidgetRepository repository,
    IFeatureInjector featureInjector,
    IEnumerable<IWidgetLifecycleListener> listeners,
    IOptions<WidgtOptions> options,
    ILogger<WidgetDeployer> logger,
    TimeProvider? timeProvider = null,
    IWidgetArchive? archive = null,
    IWidgetChangeBus? changeBus = null,
    DeploymentGate? deploymentGate = null
) : IWidgetDeployer
{
    // Deployments are rare and touch shared directories, so they are simply serialised, with synchronizing too.
    private readonly SemaphoreSlim gate = (deploymentGate ?? new DeploymentGate()).Semaphore;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly IWidgetArchive archive = archive ?? new NullWidgetArchive();
    private readonly IWidgetChangeBus changeBus = changeBus ?? new NullWidgetChangeBus();

    /// <inheritdoc />
    public Task<DeploymentResult> DeployAsync(Stream package, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        return WidgtTelemetry.TrackDeploymentAsync(
            "deploy",
            null,
            activity => DeployCoreAsync(package, activity, cancellationToken),
            _ => "success"
        );
    }

    private async Task<DeploymentResult> DeployCoreAsync(
        Stream package,
        Activity? activity,
        CancellationToken cancellationToken
    )
    {
        var limits = options.Value.Limits;
        var staging = store.NewStagingPath();
        var packageFile = staging + ".wgt";

        await gate.WaitAsync(cancellationToken);
        try
        {
            await WidgetPackage.BufferAsync(package, packageFile, limits, cancellationToken);

            var widget = WidgetPackage.ReadManifest(packageFile, limits);
            var idErrors = WidgetIdentifier.Validate(widget.WidgetId);
            if (idErrors.Count > 0)
                throw new WidgetPackageException(idErrors);

            widget.Slug = WidgetIdentifier.CreateSlug(widget.WidgetId);
            activity?.SetTag("widgt.slug", widget.Slug);
            activity?.SetTag("widgt.widget_id", widget.WidgetId);
            LogDeploying(widget.WidgetId, widget.Slug);

            if (
                registry.TryGet(widget.Slug, out var existing)
                && !string.Equals(existing.Widget.WidgetId, widget.WidgetId, StringComparison.Ordinal)
            )
            {
                throw new WidgetConflictException(
                    $"The widget \"{widget.WidgetId}\" would be served at \"{widget.Slug}\", which is already used by \"{existing.Widget.WidgetId}\"."
                );
            }

            await WidgetPackage.ExtractAsync(packageFile, staging, limits, cancellationToken);

            WidgetValidator.InferStartFile(widget, staging);
            var report = WidgetValidator.Validate(widget, staging);
            if (report.IsValid)
                report.Merge(featureInjector.Inject(widget, staging));
            if (!report.IsValid)
                throw new WidgetPackageException(report.Errors);

            widget.DeployedAt = clock.GetUtcNow();
            var (model, replacedVersion) = await ActivateAsync(widget, staging, cancellationToken);

            LogDeployed(widget.WidgetId, model.RootDirectory, report.Warnings.Count);
            await NotifyAsync(l => l.OnDeployedAsync(model, cancellationToken));
            await AnnounceAsync(widget.Slug, widget.Revision, cancellationToken);

            return new DeploymentResult(model, report.Warnings, replacedVersion);
        }
        catch (WidgetPackageException ex)
        {
            LogRejected(ex.Message);
            throw;
        }
        finally
        {
            gate.Release();
            WidgetStore.DeleteQuietly(packageFile);
            WidgetStore.DeleteQuietly(staging);
        }
    }

    /// <inheritdoc />
    public Task<bool> UndeployAsync(string slug, CancellationToken cancellationToken = default) =>
        WidgtTelemetry.TrackDeploymentAsync(
            "undeploy",
            slug,
            _ => UndeployCoreAsync(slug, cancellationToken),
            removed => removed ? "success" : "not_found"
        );

    private async Task<bool> UndeployCoreAsync(string slug, CancellationToken cancellationToken)
    {
        if (!WidgetStore.IsValidSlug(slug))
            return false;

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (
                !registry.TryGet(slug, out var model)
                && await repository.FindBySlugAsync(slug, cancellationToken) is null
            )
            {
                return false;
            }

            await repository.DeleteAsync(slug, cancellationToken);
            registry.Remove(slug);

            // Move first so that the widget disappears atomically, then delete at leisure.
            var trash = store.NewStagingPath();
            if (Directory.Exists(store.LiveDirectory(slug)))
                WidgetStore.MoveDirectory(store.LiveDirectory(slug), trash);
            WidgetStore.DeleteQuietly(trash);
            WidgetStore.DeleteQuietly(store.VersionsDirectory(slug));
            store.DeleteLocalRevision(slug);
            if (archive.IsShared)
            {
                try
                {
                    await archive.DeleteAsync(slug, null, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The widget is gone from the database, so nothing will fetch these; they are only clutter.
                    LogArchiveCleanupFailed(ex, slug);
                }
            }

            LogUndeployed(slug);
            if (model is not null)
                await NotifyAsync(l => l.OnUndeployedAsync(model, cancellationToken));
            await AnnounceAsync(slug, null, cancellationToken);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<WidgetVersion> GetVersions(string slug) =>
        WidgetStore.IsValidSlug(slug) ? store.GetVersions(slug) : [];

    /// <inheritdoc />
    public async Task<IReadOnlyList<WidgetVersion>> GetVersionsAsync(
        string slug,
        CancellationToken cancellationToken = default
    )
    {
        if (!WidgetStore.IsValidSlug(slug))
            return [];
        if (!archive.IsShared)
            return store.GetVersions(slug);

        var live = (await repository.FindBySlugAsync(slug, cancellationToken))?.Revision;
        var versions = new List<WidgetVersion>();
        foreach (var revision in await archive.ListAsync(slug, cancellationToken))
        {
            if (revision == live)
                continue;
            versions.Add(
                new WidgetVersion(
                    revision,
                    WidgetStore.ParseVersionTime(revision),
                    await ReadArchivedVersionAsync(slug, revision, cancellationToken)
                )
            );
        }
        return versions;
    }

    private async Task<string> ReadArchivedVersionAsync(
        string slug,
        string revision,
        CancellationToken cancellationToken
    )
    {
        await using var stream = await archive.OpenAsync(slug, revision, cancellationToken);
        if (stream is null)
            return string.Empty;
        await using var zip = await ZipArchive.CreateAsync(stream, ZipArchiveMode.Read, false, null, cancellationToken);
        var manifest = zip.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName, WidgetPackage.ManifestFileName, StringComparison.OrdinalIgnoreCase)
        );
        if (manifest is null)
            return string.Empty;
        try
        {
            await using var entry = await manifest.OpenAsync(cancellationToken);
            return new ConfigFileParser().Parse(entry).Version;
        }
        catch (WidgetPackageException)
        {
            return string.Empty;
        }
    }

    /// <inheritdoc />
    public Task<WidgetModel?> RollbackAsync(
        string slug,
        string? versionId = null,
        CancellationToken cancellationToken = default
    ) =>
        WidgtTelemetry.TrackDeploymentAsync(
            "rollback",
            slug,
            _ => RollbackCoreAsync(slug, versionId, cancellationToken),
            model => model is null ? "not_found" : "success"
        );

    private async Task<WidgetModel?> RollbackCoreAsync(
        string slug,
        string? versionId,
        CancellationToken cancellationToken
    )
    {
        if (!WidgetStore.IsValidSlug(slug))
            return null;

        await gate.WaitAsync(cancellationToken);
        try
        {
            versionId ??= (await GetVersionsAsync(slug, cancellationToken)).FirstOrDefault()?.VersionId;
            // Only ids Widgt makes, so an id from a request can't reach another widget's files or blobs.
            if (versionId is null || !WidgetStore.IsRevision(versionId))
                return null;

            // Copy rather than move the archived version, so it stays available.
            var staging = store.NewStagingPath();
            if (archive.IsShared)
            {
                await using var zip = await archive.OpenAsync(slug, versionId, cancellationToken);
                if (zip is null)
                    return null;
                await ZipFile.ExtractToDirectoryAsync(zip, staging, cancellationToken);
            }
            else if (store.VersionDirectory(slug, versionId) is { } versionDirectory)
            {
                CopyDirectory(versionDirectory, staging);
            }
            else
            {
                return null;
            }

            var manifest = WidgetStore.FindManifest(staging)
                ?? throw new WidgetPackageException($"Version {versionId} has no config.xml and cannot be restored.");

            var widget = WidgetStore.ParseManifest(manifest);
            widget.Slug = slug;
            widget.DeployedAt = clock.GetUtcNow();
            WidgetValidator.InferStartFile(widget, staging);

            // Versions archived before Widgt gave start pages the widget object gain it now; injecting is idempotent.
            featureInjector.Inject(widget, staging);

            var (model, _) = await ActivateAsync(widget, staging, cancellationToken);
            WidgetStore.DeleteQuietly(staging);

            LogRolledBack(slug, versionId);
            await NotifyAsync(l => l.OnDeployedAsync(model, cancellationToken));
            await AnnounceAsync(slug, widget.Revision, cancellationToken);
            return model;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Swaps the staged files in as the live copy of the widget and records it, archiving or restoring the previous
    /// copy so that a failure at any step leaves the old widget in place.
    /// </summary>
    private async Task<(WidgetModel Model, string? ReplacedVersion)> ActivateAsync(
        Widget widget,
        string staging,
        CancellationToken cancellationToken
    )
    {
        var live = store.LiveDirectory(widget.Slug);
        string? archivedVersion = null;

        // The outgoing copy is archived under its own revision, so a version's id is the revision it was live as.
        var outgoing =
            registry.TryGet(widget.Slug, out var current) && current.Widget.Revision.Length > 0
                ? current.Widget.Revision
                : store.ReadLocalRevision(widget.Slug);
        widget.Revision = store.NewRevision(widget.Slug, clock.GetUtcNow());

        // Shared first: if the archive can't take it, nothing has changed yet and the deploy fails cleanly.
        if (archive.IsShared)
        {
            using var zip = new MemoryStream();
            await ZipFile.CreateFromDirectoryAsync(staging, zip, CompressionLevel.Fastest, false, cancellationToken);
            zip.Position = 0;
            await archive.PutAsync(widget.Slug, widget.Revision, zip, cancellationToken);
        }

        if (Directory.Exists(live))
        {
            archivedVersion = string.IsNullOrEmpty(outgoing)
                ? store.ArchiveLive(widget.Slug, clock.GetUtcNow())
                : store.ArchiveLive(widget.Slug, outgoing);
        }

        try
        {
            WidgetStore.MoveDirectory(staging, live);
            await repository.UpsertAsync(widget, cancellationToken);
        }
        catch
        {
            if (Directory.Exists(live))
                WidgetStore.DeleteQuietly(live);
            if (archivedVersion is not null)
            {
                WidgetStore.MoveDirectory(Path.Combine(store.VersionsDirectory(widget.Slug), archivedVersion), live);
            }

            throw;
        }

        store.WriteLocalRevision(widget.Slug, widget.Revision);
        var model = new WidgetModel(widget, live);
        registry.Set(model);

        var keep = options.Value.MaxRetainedVersions;
        if (keep <= 0)
            WidgetStore.DeleteQuietly(store.VersionsDirectory(widget.Slug));
        else
            store.PruneVersions(widget.Slug, keep);
        await PruneArchiveAsync(widget.Slug, widget.Revision, keep, cancellationToken);

        return (model, keep > 0 ? archivedVersion : null);
    }

    /// <summary>Keeps the live revision and the newest <paramref name="keep"/> others in the shared archive.</summary>
    private async Task PruneArchiveAsync(string slug, string live, int keep, CancellationToken cancellationToken)
    {
        if (!archive.IsShared)
            return;
        try
        {
            var old = (await archive.ListAsync(slug, cancellationToken)).Where(r => r != live).Skip(Math.Max(0, keep));
            foreach (var revision in old)
                await archive.DeleteAsync(slug, revision, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogArchiveCleanupFailed(ex, slug);
        }
    }

    /// <summary>Tells other instances; a lost message is caught up by their periodic reconcile.</summary>
    private async Task AnnounceAsync(string slug, string? revision, CancellationToken cancellationToken)
    {
        try
        {
            await changeBus.PublishAsync(slug, revision, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAnnounceFailed(ex, slug);
        }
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
                // A failing listener (for example a broken SignalR connection) must not fail the deployment.
                LogListenerFailed(ex, listener.GetType().Name);
            }
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deploying widget {WidgetId} as {Slug}")]
    private partial void LogDeploying(string widgetId, string slug);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Deployed widget {WidgetId} to {Directory} with {WarningCount} warning(s)"
    )]
    private partial void LogDeployed(string widgetId, string directory, int warningCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected widget package: {Reason}")]
    private partial void LogRejected(string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Undeployed widget {Slug}")]
    private partial void LogUndeployed(string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rolled widget {Slug} back to version {VersionId}")]
    private partial void LogRolledBack(string slug, string versionId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not remove old revisions of widget {Slug} from the archive"
    )]
    private partial void LogArchiveCleanupFailed(Exception exception, string slug);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not tell other instances about widget {Slug}; they will catch up when they next reconcile"
    )]
    private partial void LogAnnounceFailed(Exception exception, string slug);

    [LoggerMessage(Level = LogLevel.Error, Message = "Widget lifecycle listener {Listener} failed")]
    private partial void LogListenerFailed(Exception exception, string listener);
}
