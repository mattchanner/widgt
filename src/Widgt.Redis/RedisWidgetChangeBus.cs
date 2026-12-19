// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Widgt.Core.Storage;

namespace Widgt.Redis;

/// <summary>
/// Announces widget changes on the Redis channel <c>{prefix}:changes</c> as
/// <c>{"slug":…,"revision":…|null,"origin":…}</c>. Each bus has its own origin, so an instance ignores
/// its own announcements. A change missed while Redis was away is caught by the periodic reconcile.
/// </summary>
public sealed class RedisWidgetChangeBus : IWidgetChangeBus
{
    private readonly IConnectionMultiplexer redis;
    private readonly RedisChannel channel;
    private readonly ILogger logger;
    private readonly string origin = Guid.NewGuid().ToString("n");
    private readonly Lock gate = new();
    private Func<string, CancellationToken, Task>[] handlers = [];
    private Task? listening;

    /// <summary>Creates a bus on <paramref name="redis"/> that uses the channel <c>{channelPrefix}:changes</c>.</summary>
    public RedisWidgetChangeBus(
        IConnectionMultiplexer redis,
        string channelPrefix,
        ILogger<RedisWidgetChangeBus>? logger = null
    )
    {
        ArgumentNullException.ThrowIfNull(redis);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelPrefix);
        this.redis = redis;
        channel = RedisChannel.Literal(channelPrefix + ":changes");
        this.logger = logger ?? NullLogger<RedisWidgetChangeBus>.Instance;
    }

    /// <inheritdoc />
    public async Task PublishAsync(string slug, string? revision, CancellationToken cancellationToken)
    {
        var message = JsonSerializer.Serialize(new Change(slug, revision, origin), ChangeJson.Default.Change);
        await redis.GetSubscriber().PublishAsync(channel, message).WaitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public IDisposable Subscribe(Func<string, CancellationToken, Task> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        lock (gate)
            handlers = [.. handlers, onChanged];
        _ = ReadyAsync();
        return new Subscription(this, onChanged);
    }

    /// <summary>Completes once this bus is listening on Redis. A failed attempt is retried on the next call.</summary>
    public Task ReadyAsync()
    {
        lock (gate)
        {
            if (listening is null || listening.IsFaulted || listening.IsCanceled)
                listening = ListenAsync();
            return listening;
        }
    }

    private async Task ListenAsync()
    {
        try
        {
            var queue = await redis.GetSubscriber().SubscribeAsync(channel);
            queue.OnMessage(DispatchAsync);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Could not listen for widget changes on Redis; the periodic reconcile will catch up."
            );
            throw;
        }
    }

    private async Task DispatchAsync(ChannelMessage message)
    {
        Change? change;
        try
        {
            change = JsonSerializer.Deserialize(message.Message.ToString(), ChangeJson.Default.Change);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Ignored a widget change on {Channel} that was not understood.", channel);
            return;
        }
        if (change is null || string.IsNullOrEmpty(change.Slug) || change.Origin == origin)
            return;

        Func<string, CancellationToken, Task>[] current;
        lock (gate)
            current = handlers;
        foreach (var handler in current)
        {
            try
            {
                await handler(change.Slug, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Catching up with a change to {Slug} failed.", change.Slug);
            }
        }
    }

    private void Remove(Func<string, CancellationToken, Task> handler)
    {
        lock (gate)
        {
            var at = Array.IndexOf(handlers, handler);
            if (at >= 0)
                handlers = [.. handlers[..at], .. handlers[(at + 1)..]];
        }
    }

    private sealed class Subscription(RedisWidgetChangeBus bus, Func<string, CancellationToken, Task> handler)
        : IDisposable
    {
        public void Dispose() => bus.Remove(handler);
    }
}

internal sealed record Change(
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("revision")] string? Revision,
    [property: JsonPropertyName("origin")] string Origin
);

[JsonSerializable(typeof(Change))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
internal sealed partial class ChangeJson : JsonSerializerContext;
