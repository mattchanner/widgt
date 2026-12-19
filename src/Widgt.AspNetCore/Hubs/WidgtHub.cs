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
public sealed class WidgtHub(WidgtHubInstance instance) : Hub<IWidgtHubClient>
{
    /// <inheritdoc />
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, instance.Group);
        await base.OnConnectedAsync();
    }
}

/// <summary>
/// Names the group of clients connected to this server instance. With a SignalR backplane, a message to all clients
/// would also reach other instances' clients before those instances have the new files; each instance tells its
/// own clients once it serves them.
/// </summary>
public sealed class WidgtHubInstance
{
    /// <summary>The group every connection to this instance joins.</summary>
    public string Group { get; } = "widgt-instance-" + Guid.NewGuid().ToString("n");
}

/// <summary>Forwards deployment events to the clients connected to this instance's <see cref="WidgtHub"/>.</summary>
public sealed class SignalRWidgetNotifier(IHubContext<WidgtHub, IWidgtHubClient> hub, WidgtHubInstance instance)
    : IWidgetLifecycleListener
{
    /// <inheritdoc />
    public Task OnDeployedAsync(WidgetModel widget, CancellationToken cancellationToken) =>
        hub.Clients.Group(instance.Group).WidgetDeployed(widget.Widget.WidgetId, widget.Slug);

    /// <inheritdoc />
    public Task OnUndeployedAsync(WidgetModel widget, CancellationToken cancellationToken) =>
        hub.Clients.Group(instance.Group).WidgetUndeployed(widget.Widget.WidgetId, widget.Slug);
}
