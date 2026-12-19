// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using Widgt.Core.Storage;

namespace Widgt.Tests;

/// <summary>A shared archive in memory, for tests of several instances in one process.</summary>
internal sealed class InMemoryWidgetArchive : IWidgetArchive
{
    private readonly ConcurrentDictionary<(string Slug, string Revision), byte[]> blobs = new();

    /// <summary>When set, every call fails, as when the storage account can't be reached.</summary>
    public bool Unreachable { get; set; }

    public bool IsShared => true;

    public async Task PutAsync(string slug, string revision, Stream zip, CancellationToken cancellationToken)
    {
        Check();
        using var copy = new MemoryStream();
        await zip.CopyToAsync(copy, cancellationToken);
        blobs[(slug, revision)] = copy.ToArray();
    }

    public Task<Stream?> OpenAsync(string slug, string revision, CancellationToken cancellationToken)
    {
        Check();
        return Task.FromResult<Stream?>(
            blobs.TryGetValue((slug, revision), out var bytes) ? new MemoryStream(bytes, writable: false) : null
        );
    }

    public Task<IReadOnlyList<string>> ListAsync(string slug, CancellationToken cancellationToken)
    {
        Check();
        return Task.FromResult<IReadOnlyList<string>>([
            .. blobs.Keys.Where(k => k.Slug == slug).Select(k => k.Revision).OrderDescending(StringComparer.Ordinal),
        ]);
    }

    public Task DeleteAsync(string slug, string? revision, CancellationToken cancellationToken)
    {
        Check();
        foreach (var key in blobs.Keys.Where(k => k.Slug == slug && (revision is null || k.Revision == revision)))
            blobs.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    private void Check()
    {
        if (Unreachable)
            throw new IOException("The archive can't be reached.");
    }
}

/// <summary>A change bus in memory: each instance gets its own <see cref="IWidgetChangeBus"/> from <see cref="Join"/>.</summary>
internal sealed class InMemoryChangeHub
{
    private readonly List<Bus> buses = [];

    /// <summary>When set, announcements are lost, as in a Redis outage.</summary>
    public bool Dropping { get; set; }

    public IWidgetChangeBus Join()
    {
        var bus = new Bus(this);
        lock (buses)
            buses.Add(bus);
        return bus;
    }

    private async Task DeliverAsync(Bus from, string slug, CancellationToken cancellationToken)
    {
        if (Dropping)
            return;
        Bus[] others;
        lock (buses)
            others = [.. buses.Where(b => b != from)];
        foreach (var bus in others)
        foreach (var handler in bus.Handlers.ToArray())
            await handler(slug, cancellationToken);
    }

    private sealed class Bus(InMemoryChangeHub hub) : IWidgetChangeBus
    {
        public List<Func<string, CancellationToken, Task>> Handlers { get; } = [];

        public Task PublishAsync(string slug, string? revision, CancellationToken cancellationToken) =>
            hub.DeliverAsync(this, slug, cancellationToken);

        public IDisposable Subscribe(Func<string, CancellationToken, Task> onChanged)
        {
            Handlers.Add(onChanged);
            return new Unsubscriber(() => Handlers.Remove(onChanged));
        }
    }

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
