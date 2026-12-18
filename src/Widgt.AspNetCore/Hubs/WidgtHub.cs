// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.SignalR;
using Widgt.Contracts;
using Widgt.Core.Deployment;
using Widgt.Core.Model;

namespace Widgt.AspNetCore.Hubs;

/// <summary>
/// Pushes deployment notifications to connected clients. It deliberately exposes no methods clients can call:
/// only the server announces deployments.
/// </summary>
public sealed class WidgtHub : Hub<IWidgtHubClient>;

/// <summary>Forwards deployment events to every client connected to <see cref="WidgtHub"/>.</summary>
public sealed class SignalRWidgetNotifier(IHubContext<WidgtHub, IWidgtHubClient> hub) : IWidgetLifecycleListener
{
    /// <inheritdoc />
    public Task OnDeployedAsync(WidgetModel widget, CancellationToken cancellationToken) =>
        hub.Clients.All.WidgetDeployed(widget.Widget.WidgetId, widget.Slug);

    /// <inheritdoc />
    public Task OnUndeployedAsync(WidgetModel widget, CancellationToken cancellationToken) =>
        hub.Clients.All.WidgetUndeployed(widget.Widget.WidgetId, widget.Slug);
}
