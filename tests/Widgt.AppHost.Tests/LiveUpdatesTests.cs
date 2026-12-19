// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Aspire.Hosting.Testing;
using Widgt.Client;

namespace Widgt.AppHost.Tests;

[Collection("apphost")]
public sealed class LiveUpdatesTests(AppHostFixture fixture)
{
    [Fact]
    public async Task Hub_clients_hear_deploys_through_the_load_balancer()
    {
        Docker.Require();
        var root = fixture.App.GetEndpoint("widgt", "http");
        var id = "http://example.org/live-" + Guid.NewGuid().ToString("n")[..8];
        var heard = Enumerable
            .Range(0, 5)
            .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();

        // Several connections through the load balancer land on both servers, with no sticky sessions.
        var connections = heard
            .Select(done =>
                WidgtClient.CreateHubConnection(
                    root,
                    (widgetId, _) =>
                    {
                        if (widgetId == id)
                            done.TrySetResult();
                    },
                    (_, _) => { }
                )
            )
            .ToArray();
        try
        {
            foreach (var connection in connections)
                await connection.StartAsync().WaitAsync(TimeSpan.FromSeconds(10));

            using var http = fixture.App.CreateHttpClient("widgt");
            await new WidgtClient(http).DeployAsync(AppHostTests.Package(id), "w.wgt");

            await Task.WhenAll(heard.Select(h => h.Task)).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            foreach (var connection in connections)
                await connection.DisposeAsync();
        }
    }
}
