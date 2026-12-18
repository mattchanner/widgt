// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Core.Storage;

/// <summary>Tells the other instances of a server that a widget changed, so they can catch up.</summary>
public interface IWidgetChangeBus
{
    /// <summary>Announces that a widget's live revision changed; <paramref name="revision"/> is null when it was removed.</summary>
    Task PublishAsync(string slug, string? revision, CancellationToken cancellationToken);

    /// <summary>
    /// Calls <paramref name="onChanged"/> with the slug of each widget another instance changed. An instance's own
    /// announcements are not delivered to it. Dispose the result to stop.
    /// </summary>
    IDisposable Subscribe(Func<string, CancellationToken, Task> onChanged);
}

/// <summary>No other instances to tell.</summary>
public sealed class NullWidgetChangeBus : IWidgetChangeBus
{
    public Task PublishAsync(string slug, string? revision, CancellationToken cancellationToken) => Task.CompletedTask;

    public IDisposable Subscribe(Func<string, CancellationToken, Task> onChanged) => new Nothing();

    private sealed class Nothing : IDisposable
    {
        public void Dispose() { }
    }
}
