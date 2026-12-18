// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;
using Widgt.Core.Storage;
using Widgt.Redis;

namespace Widgt.Extensions.Tests;

public sealed class RedisRegistrationTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    public sealed class TestHub : Hub;

    [Fact]
    public async Task AddWidgtRedis_replaces_the_change_bus_and_the_signalr_backplane()
    {
        Assert.SkipUnless(Docker.Available, Docker.Missing);
        var prefix = "r" + Guid.NewGuid().ToString("n");
        var services = new ServiceCollection();
        services.AddLogging();
        services.TryAddSingleton<IWidgetChangeBus, NullWidgetChangeBus>();

        services.AddWidgtRedis(
            Configuration(("Widgt:Redis:Configuration", redis.Configuration), ("Widgt:Redis:ChannelPrefix", prefix))
        );

        await using var provider = services.BuildServiceProvider();
        Assert.Contains("Redis", provider.GetRequiredService<HubLifetimeManager<TestHub>>().GetType().Name);
        var bus = Assert.IsType<RedisWidgetChangeBus>(provider.GetRequiredService<IWidgetChangeBus>());

        await using var watcher = await ConnectionMultiplexer.ConnectAsync(redis.Configuration);
        var message = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await watcher
            .GetSubscriber()
            .SubscribeAsync(RedisChannel.Literal(prefix + ":changes"), (_, value) => message.TrySetResult(value!));
        await bus.PublishAsync("e-w", "r1", default);
        Assert.Contains("\"e-w\"", await message.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void The_channel_prefix_defaults_to_widgt()
    {
        Assert.Equal("widgt", new WidgtRedisOptions().ChannelPrefix);
    }

    [Fact]
    public void A_missing_configuration_is_reported()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddWidgtRedis(Configuration())
        );
        Assert.Contains("Widgt:Redis:Configuration", error.Message);
    }
}
