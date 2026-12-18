// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Widgt.Core;
using Widgt.Core.Deployment;
using Widgt.Core.Storage;

namespace Widgt.AspNetCore.Hosting;

/// <summary>
/// Keeps a scaled-out instance level with the others: fetches a widget when another instance announces a change, and
/// checks every widget periodically (<c>Widgt:Sync:ReconcileSeconds</c>) for changes whose messages were lost. Does
/// nothing without a shared archive.
/// </summary>
public sealed class WidgetSyncService(
    IWidgetArchive archive,
    IWidgetChangeBus changeBus,
    WidgetSynchronizer synchronizer,
    IOptions<WidgtOptions> options,
    TimeProvider clock
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!archive.IsShared)
            return;

        using var subscription = changeBus.Subscribe((slug, ct) => synchronizer.SyncAsync(slug, ct));

        var seconds = options.Value.Sync.ReconcileSeconds;
        if (seconds <= 0)
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await synchronizer.SyncAllAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }
}
