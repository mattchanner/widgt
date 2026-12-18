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
}
