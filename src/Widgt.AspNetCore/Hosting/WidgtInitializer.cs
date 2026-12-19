// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Widgt.Core;
using Widgt.Core.Deployment;
using Widgt.Core.Packaging;

namespace Widgt.AspNetCore.Hosting;

/// <summary>
/// Prepares Widgt when the host starts: clears interrupted uploads, loads the widget registry and deploys any
/// seed packages. Database migration, when used, must run before the host starts.
/// </summary>
public sealed partial class WidgtInitializer(
    WidgetStore store,
    IWidgetRegistry registry,
    IWidgetDeployer deployer,
    WidgetSynchronizer synchronizer,
    IOptions<WidgtOptions> options,
    ILogger<WidgtInitializer> logger
) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        store.ClearStaging();
        // Scaled out: fetch whatever changed while this instance was away before loading the registry.
        await synchronizer.SyncAllAsync(cancellationToken);
        await registry.InitializeAsync(cancellationToken);
        await SeedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task SeedAsync(CancellationToken cancellationToken)
    {
        var seedDirectory = options.Value.SeedDirectory;
        if (string.IsNullOrWhiteSpace(seedDirectory))
            return;

        if (!Directory.Exists(seedDirectory))
        {
            LogSeedDirectoryMissing(seedDirectory);
            return;
        }

        foreach (var package in Directory.EnumerateFiles(seedDirectory, "*.wgt").Order(StringComparer.Ordinal))
        {
            try
            {
                var manifest = WidgetPackage.ReadManifest(package, options.Value.Limits);
                if (
                    WidgetIdentifier.Validate(manifest.WidgetId).Count == 0
                    && registry.TryGet(WidgetIdentifier.CreateSlug(manifest.WidgetId), out _)
                )
                {
                    continue;
                }

                await using var stream = File.OpenRead(package);
                var result = await deployer.DeployAsync(stream, cancellationToken);
                LogSeeded(Path.GetFileName(package), result.Widget.Slug);
            }
            catch (Exception ex) when (ex is WidgetPackageException or WidgetConflictException or IOException)
            {
                LogSeedFailed(ex, Path.GetFileName(package));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Seed directory {Directory} does not exist")]
    private partial void LogSeedDirectoryMissing(string directory);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded {Package} as {Slug}")]
    private partial void LogSeeded(string package, string slug);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not seed {Package}")]
    private partial void LogSeedFailed(Exception exception, string package);
}
