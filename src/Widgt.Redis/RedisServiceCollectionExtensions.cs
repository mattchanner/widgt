// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Widgt.Core.Storage;

namespace Widgt.Redis;

/// <summary>How Widgt reaches Redis. Bound from <c>Widgt:Redis</c>.</summary>
public sealed class WidgtRedisOptions
{
    /// <summary>The configuration section these options are read from.</summary>
    public const string Section = "Widgt:Redis";

    /// <summary>A StackExchange.Redis configuration string, such as <c>localhost:6379</c>.</summary>
    public string? Configuration { get; set; }

    /// <summary>Starts every channel Widgt uses, so several Widgt deployments can share one Redis.</summary>
    public string ChannelPrefix { get; set; } = "widgt";
}

/// <summary>Registers Redis as the SignalR backplane and the widget change bus.</summary>
public static class RedisServiceCollectionExtensions
{
    /// <summary>
    /// Shares pub/sub messages between server instances through Redis, and tells the other instances when a
    /// widget changes. Reads <c>Widgt:Redis</c> from <paramref name="configuration"/>; one Redis connection
    /// serves both.
    /// </summary>
    public static IServiceCollection AddWidgtRedis(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new WidgtRedisOptions();
        configuration.GetSection(WidgtRedisOptions.Section).Bind(options);
        if (string.IsNullOrWhiteSpace(options.Configuration))
            throw new InvalidOperationException(
                $"Set {WidgtRedisOptions.Section}:Configuration to share widgets and messages through Redis."
            );
        if (string.IsNullOrWhiteSpace(options.ChannelPrefix))
            throw new InvalidOperationException($"{WidgtRedisOptions.Section}:ChannelPrefix cannot be empty.");

        var redisConfiguration = ConfigurationOptions.Parse(options.Configuration);
        // Start even when Redis is down, and keep trying: a reconcile catches up what was missed.
        redisConfiguration.AbortOnConnectFail = false;
        var connection = new Lazy<IConnectionMultiplexer>(() => ConnectionMultiplexer.Connect(redisConfiguration));

        services.TryAddSingleton(_ => connection.Value);
        services
            .AddSignalR()
            .AddStackExchangeRedis(redis =>
            {
                redis.Configuration.ChannelPrefix = RedisChannel.Literal(options.ChannelPrefix);
                redis.ConnectionFactory = _ => Task.FromResult(connection.Value);
            });
        services.Replace(
            ServiceDescriptor.Singleton<IWidgetChangeBus>(provider => new RedisWidgetChangeBus(
                connection.Value,
                options.ChannelPrefix,
                provider.GetService<ILogger<RedisWidgetChangeBus>>()
            ))
        );
        return services;
    }
}
