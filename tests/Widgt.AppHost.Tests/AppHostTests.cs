// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace Widgt.AppHost.Tests;

[Collection("apphost")]
public sealed class AppHostTests(AppHostFixture fixture)
{
    [Fact]
    public async Task All_resources_become_healthy()
    {
        Docker.Require();
        using var timeout = new CancellationTokenSource(AppHostFixture.StartUp);

        foreach (var name in new[] { "widgt", "widgt-a", "widgt-b", "dashboard", "postgres", "redis", "storage" })
            await fixture.App.ResourceNotifications.WaitForResourceAsync(
                name,
                KnownResourceStates.Running,
                timeout.Token
            );

        using var widgt = fixture.App.CreateHttpClient("widgt");
        using var health = await widgt.GetAsync("/health", timeout.Token);
        Assert.True(health.IsSuccessStatusCode, $"/health answered {(int)health.StatusCode}");
    }

    [Fact]
    public async Task The_samples_are_deployed()
    {
        Docker.Require();
        using var timeout = new CancellationTokenSource(AppHostFixture.StartUp);

        var seed = await fixture.App.ResourceNotifications.WaitForResourceAsync(
            "seed",
            e => KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text),
            timeout.Token
        );

        Assert.Equal(0, seed.Snapshot.ExitCode);
        using var widgt = fixture.App.CreateHttpClient("widgt");
        var listed = await widgt.GetFromJsonAsync<JsonElement[]>("/api/widgt", timeout.Token);
        var names = listed!.Select(w => w.GetProperty("slug").GetString()).ToArray();
        foreach (var sample in new[] { "life", "messages", "proverbs", "world-clocks", "bubble-blast" })
            Assert.Contains(names, slug => slug!.Contains(sample, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_dashboard_points_at_the_servers()
    {
        Docker.Require();
        using var dashboard = fixture.App.CreateHttpClient("dashboard");
        var widgtEndpoint = fixture.App.GetEndpoint("widgt", "http");

        using var config = JsonDocument.Parse(await dashboard.GetStringAsync("/config.json"));

        Assert.Equal(widgtEndpoint.ToString().TrimEnd('/'), config.RootElement.GetProperty("widgtServer").GetString());
    }

    [Fact]
    public async Task The_servers_share_widgets_through_the_containers()
    {
        Docker.Require();
        using var widgt = fixture.App.CreateHttpClient("widgt");

        // Anonymous management is on in the AppHost (local only), so no API key.
        var client = new Widgt.Client.WidgtClient(widgt);
        using var package = Package("http://example.org/apphost-" + Guid.NewGuid().ToString("n")[..8]);
        var result = await client.DeployAsync(package, "w.wgt");

        // The other server catches up within moments. Then requests through the load balancer reach both servers, and
        // every one sees the widget.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        var run = 0;
        var last = 0;
        while (run < 10 && DateTime.UtcNow < deadline)
        {
            using var response = await widgt.GetAsync(result.Widget.StartFilePath);
            last = (int)response.StatusCode;
            run = response.IsSuccessStatusCode ? run + 1 : 0;
            if (run == 0)
                await Task.Delay(200);
        }
        Assert.True(run == 10, $"the widget was not served by every server; last answer {last}");
        var listed = await widgt.GetFromJsonAsync<JsonElement[]>("/api/widgt");
        Assert.Contains(listed!, w => w.GetProperty("slug").GetString() == result.Widget.Slug);
    }

    internal static MemoryStream Package(string id)
    {
        var stream = new MemoryStream();
        using (
            var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true)
        )
        {
            using (var writer = new StreamWriter(zip.CreateEntry("config.xml").Open()))
                writer.Write(
                    $"""<widget xmlns="http://www.w3.org/ns/widgets" id="{id}" version="1.0"><name>AppHost test</name></widget>"""
                );
            using (var writer = new StreamWriter(zip.CreateEntry("index.html").Open()))
                writer.Write("<!DOCTYPE html><html><head><title>t</title></head><body>hello</body></html>");
        }
        stream.Position = 0;
        return stream;
    }
}
