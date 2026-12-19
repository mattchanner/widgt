// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text.Json;
using StackExchange.Redis;
using Testcontainers.Redis;
using Widgt.Redis;

namespace Widgt.Extensions.Tests;

/// <summary>One Redis container for the change bus tests.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private RedisContainer? container;

    public string Configuration => container!.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        if (!Docker.Available)
            return;
        container = new RedisBuilder("redis:7.4-alpine").Build();
        await container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
            await container.DisposeAsync();
    }
}

public sealed class RedisChangeBusTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly List<ConnectionMultiplexer> connections = [];
    private readonly string prefix = "t" + Guid.NewGuid().ToString("n");

    // Each "instance" has its own connection, as separate server processes would.
    private async Task<RedisWidgetChangeBus> InstanceAsync()
    {
        Docker.Require();
        var connection = await ConnectionMultiplexer.ConnectAsync(redis.Configuration);
        connections.Add(connection);
        return new RedisWidgetChangeBus(connection, prefix);
    }

    private static (Func<string, CancellationToken, Task> Handler, Task<string> First) Listener()
    {
        var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        return (
            (slug, _) =>
            {
                first.TrySetResult(slug);
                return Task.CompletedTask;
            },
            first.Task
        );
    }

    [Fact]
    public async Task Other_instances_receive_a_change()
    {
        var a = await InstanceAsync();
        var b = await InstanceAsync();
        var (handler, first) = Listener();
        using var _ = b.Subscribe(handler);
        await b.ReadyAsync();

        await a.PublishAsync("e-w", "20260101T000000000Z", default);

        Assert.Equal("e-w", await first.WaitAsync(Patience));
    }

    [Fact]
    public async Task An_instance_does_not_receive_its_own_change()
    {
        var a = await InstanceAsync();
        var b = await InstanceAsync();
        var received = new List<string>();
        var sentinel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = a.Subscribe(
            (slug, _) =>
            {
                lock (received)
                    received.Add(slug);
                if (slug == "from-b")
                    sentinel.TrySetResult();
                return Task.CompletedTask;
            }
        );
        await a.ReadyAsync();

        await a.PublishAsync("from-a", "20260101T000000000Z", default);
        await b.PublishAsync("from-b", "20260101T000000000Z", default);
        await sentinel.Task.WaitAsync(Patience);

        Assert.Equal(["from-b"], received);
    }

    [Fact]
    public async Task A_removal_carries_a_null_revision()
    {
        var a = await InstanceAsync();
        var watcher = await ConnectionMultiplexer.ConnectAsync(redis.Configuration);
        connections.Add(watcher);
        var message = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await watcher
            .GetSubscriber()
            .SubscribeAsync(RedisChannel.Literal(prefix + ":changes"), (_, value) => message.TrySetResult(value!));

        await a.PublishAsync("e-w", null, default);

        using var json = JsonDocument.Parse(await message.Task.WaitAsync(Patience));
        Assert.Equal("e-w", json.RootElement.GetProperty("slug").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("revision").ValueKind);
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("origin").GetString()));
    }

    [Fact]
    public async Task A_failing_handler_does_not_stop_later_changes()
    {
        var a = await InstanceAsync();
        var b = await InstanceAsync();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = b.Subscribe(
            (slug, _) =>
            {
                if (slug == "second")
                    second.TrySetResult();
                throw new InvalidOperationException("boom");
            }
        );
        await b.ReadyAsync();

        await a.PublishAsync("first", "r", default);
        await a.PublishAsync("second", "r", default);

        await second.Task.WaitAsync(Patience);
    }

    [Fact]
    public async Task Unsubscribing_stops_delivery()
    {
        var a = await InstanceAsync();
        var b = await InstanceAsync();
        var received = new List<string>();
        var later = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscription = b.Subscribe(
            (slug, _) =>
            {
                lock (received)
                    received.Add(slug);
                return Task.CompletedTask;
            }
        );
        using var __ = b.Subscribe(
            (slug, _) =>
            {
                if (slug == "after")
                    later.TrySetResult();
                return Task.CompletedTask;
            }
        );
        await b.ReadyAsync();

        subscription.Dispose();
        await a.PublishAsync("after", "r", default);
        await later.Task.WaitAsync(Patience);

        Assert.Empty(received);
    }

    [Fact]
    public async Task An_instance_that_starts_before_redis_listens_once_redis_is_up()
    {
        Docker.Require();
        // A Redis that isn't running yet, on a port we know before it starts.
        int port;
        using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        }
        await using var late = new RedisBuilder("redis:7.4-alpine").WithPortBinding(port, 6379).Build();
        var configuration = ConfigurationOptions.Parse($"127.0.0.1:{port}");
        configuration.AbortOnConnectFail = false;
        configuration.ConnectRetry = 1;
        var early = await ConnectionMultiplexer.ConnectAsync(configuration);
        connections.Add(early);
        var bus = new RedisWidgetChangeBus(early, prefix);
        var (handler, first) = Listener();
        using var _ = bus.Subscribe(handler);
        await Task.Delay(500); // Let the first attempt to listen fail.

        await late.StartAsync();
        var other = await ConnectionMultiplexer.ConnectAsync($"127.0.0.1:{port}");
        connections.Add(other);
        var sender = new RedisWidgetChangeBus(other, prefix);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!first.IsCompleted && DateTime.UtcNow < deadline)
        {
            await sender.PublishAsync("e-w", "r", default);
            await Task.Delay(250);
        }

        Assert.Equal("e-w", await first.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in connections)
            await connection.DisposeAsync();
    }
}
