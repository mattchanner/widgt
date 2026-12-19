// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text.Json;
using Microsoft.Playwright;
using Widgt.Tests;
using static Microsoft.Playwright.Assertions;

namespace Widgt.Browser.Tests;

/// <summary>The dashboard sample, served from the test server with its config pointing back at it.</summary>
[Collection("browser")]
public class DashboardTests(LiveServer server, BrowserFixture browser)
{
    private async Task<IPage> OpenDashboardAsync()
    {
        var source = Path.Combine(Repository.Root(), "samples", "Widgt.Dashboard", "wwwroot");
        var name = "dashboard-" + Guid.NewGuid().ToString("n");
        var target = Path.Combine(server.HostPagesDirectory, name);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        await File.WriteAllTextAsync(
            Path.Combine(target, "config.json"),
            JsonSerializer.Serialize(new { widgtServer = server.BaseAddress.ToString().TrimEnd('/') })
        );

        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, $"test-host/{name}/index.html").ToString());
        return page;
    }

    [Fact]
    public async Task Pinning_a_widget_shows_it_on_the_board()
    {
        await server.DeployAsync(Samples.Path("life"));
        var page = await OpenDashboardAsync();

        await page.Locator(".catalogue-entry, #catalogue li")
            .Filter(new() { HasText = "Game of Life" })
            .GetByRole(AriaRole.Button, new() { Name = "Add" })
            .ClickAsync();

        var tile = page.Locator(".tile").Filter(new() { HasText = "Game of Life" });
        await Expect(tile.Locator("widgt-widget")).ToHaveCountAsync(1);
        await Expect(tile.Locator("widgt-widget").FrameLocator("iframe").Locator("#random")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Details_list_the_topics_a_widget_declares()
    {
        await server.DeployAsync(Samples.Path("life"));
        var page = await OpenDashboardAsync();
        var tile = await PinAsync(page, "Game of Life");

        await tile.Locator("[data-action=details]").ClickAsync();

        var details = page.Locator("#details-list");
        await Expect(details).ToContainTextAsync("Publishes");
        await Expect(details.Locator("dt:has-text('Publishes') + dd")).ToHaveTextAsync("life.state");
        await Expect(details.Locator("dt:has-text('Subscribes') + dd")).ToHaveTextAsync("life.command, host.theme");
    }

    private async Task<string> DeployPageAsync(string id, string name, string body)
    {
        var path = Path.Combine(server.HostPagesDirectory, Guid.NewGuid().ToString("n") + ".wgt");
        var manifest = TestPackages
            .Manifest(id)
            .Replace("<name>Test widget</name>", $"<name>{name}</name>", StringComparison.Ordinal);
        await using (var file = File.Create(path))
            await TestPackages
                .Create(new Dictionary<string, string> { ["config.xml"] = manifest, ["index.html"] = body })
                .CopyToAsync(file);
        return await server.DeployAsync(path);
    }

    private static async Task<ILocator> PinAsync(IPage page, string name)
    {
        await page.Locator("#catalogue li")
            .Filter(new() { HasText = name })
            .GetByRole(AriaRole.Button, new() { Name = "Add" })
            .ClickAsync();
        var tile = page.Locator(".tile").Filter(new() { HasText = name });
        await page.WaitForFunctionAsync(
            "n => [...document.querySelectorAll('.tile')].some(t => t.textContent.includes(n) && t.querySelector('widgt-widget').liveConnected)",
            name
        );
        return tile;
    }

    [Fact]
    public async Task A_redeployed_tile_is_marked_updated()
    {
        await DeployPageAsync("http://e/dash-updated", "Dash updated", "<p>one</p>");
        var page = await OpenDashboardAsync();
        var tile = await PinAsync(page, "Dash updated");

        await DeployPageAsync("http://e/dash-updated", "Dash updated", "<p>two</p>");

        await Expect(tile).ToHaveAttributeAsync("data-flash", "Updated");
        await Expect(tile.Locator("widgt-widget").FrameLocator("iframe").Locator("p")).ToHaveTextAsync("two");
    }

    [Fact]
    public async Task Other_deployments_leave_tiles_running()
    {
        await DeployPageAsync("http://e/dash-steady", "Dash steady", "<p>steady</p>");
        var page = await OpenDashboardAsync();
        var tile = await PinAsync(page, "Dash steady");
        await tile.Locator("widgt-widget")
            .FrameLocator("iframe")
            .Locator("p")
            .EvaluateAsync("p => p.dataset.marked = 'yes'");

        await DeployPageAsync("http://e/dash-other", "Dash other", "<p>other</p>");
        await Expect(page.Locator("#catalogue li").Filter(new() { HasText = "Dash other" })).ToBeVisibleAsync();

        await Expect(tile.Locator("widgt-widget").FrameLocator("iframe").Locator("p[data-marked=yes]"))
            .ToHaveCountAsync(1);
    }
}
