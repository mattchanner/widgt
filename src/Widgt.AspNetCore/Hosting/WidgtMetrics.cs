// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Widgt.Core;
using Widgt.Core.Deployment;

namespace Widgt.AspNetCore.Hosting;

/// <summary>
/// Publishes <c>widgt.widgets.deployed</c>, observed from this host's registry. The meter comes from the host's
/// <see cref="IMeterFactory"/>, so it is disposed with the host rather than outliving it.
/// </summary>
internal sealed class WidgtMetrics(IMeterFactory meters, IWidgetRegistry registry) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        meters
            .Create(WidgtTelemetry.Name)
            .CreateObservableGauge(
                "widgt.widgets.deployed",
                () => registry.GetAll().Count,
                description: "Widgets currently deployed"
            );
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
