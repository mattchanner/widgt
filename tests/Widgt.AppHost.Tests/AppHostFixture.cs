// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Widgt.AppHost.Tests;

/// <summary>
/// The whole AppHost, started once for every test in the collection, without data volumes so each run starts
/// from empty containers.
/// </summary>
public sealed class AppHostFixture : IAsyncLifetime
{
    public static readonly TimeSpan StartUp = TimeSpan.FromMinutes(5);

    private DistributedApplication? app;

    public DistributedApplication App => app ?? throw new InvalidOperationException("Docker is not available.");

    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailable())
            return;
        using var timeout = new CancellationTokenSource(StartUp);
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Widgt_AppHost>(
            ["--Widgt:Ephemeral=true"],
            timeout.Token
        );
        builder.Services.AddLogging(logging =>
            logging.SetMinimumLevel(LogLevel.Warning).AddFilter("Widgt.AppHost.Resources", LogLevel.Information)
        );
        foreach (var name in new[] { "widgt", "dashboard" })
            if (!builder.Resources.Any(r => r.Name == name))
                throw new InvalidOperationException($"The AppHost has no \"{name}\" resource.");
        app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("widgt-a", timeout.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("widgt-b", timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync("widgt", KnownResourceStates.Running, timeout.Token);
        await app.ResourceNotifications.WaitForResourceAsync("dashboard", KnownResourceStates.Running, timeout.Token);
    }

    private static bool DockerAvailable()
    {
        try
        {
            Docker.Require();
            return true;
        }
        catch (Exception ex) when (ex.GetType().Name.Contains("Skip", StringComparison.Ordinal))
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
            await app.DisposeAsync();
    }
}

[CollectionDefinition("apphost")]
public sealed class AppHostCollection : ICollectionFixture<AppHostFixture>;
