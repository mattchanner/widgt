// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Playwright;
using Widgt.Tests;

namespace Widgt.Browser.Tests;

[Collection("browser")]
public class WidgetObjectBrowserTests(LiveServer server, BrowserFixture browser)
{
    private const string Preferences = """
        <preference name="city" value="London"/>
        <preference name="mode" value="fixed" readonly="true"/>
        """;

    private async Task<string> DeployAsync(string id)
    {
        var path = Path.Combine(server.HostPagesDirectory, Guid.NewGuid().ToString("n") + ".wgt");
        await using (var file = File.Create(path))
        {
            await TestPackages.Simple(id, Preferences, version: "1.2").CopyToAsync(file);
        }
        return await server.DeployAsync(path);
    }

    private async Task<IPage> OpenAsync(string slug)
    {
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, $"widgt/{slug}/index.html").ToString());
        return page;
    }

    [Fact]
    public async Task Exposes_the_manifest()
    {
        var page = await OpenAsync(await DeployAsync("http://e/prefs-manifest"));

        Assert.Equal("Test widget", await page.EvaluateAsync<string>("widget.name"));
        Assert.Equal("1.2", await page.EvaluateAsync<string>("widget.version"));
        Assert.Equal("http://e/prefs-manifest", await page.EvaluateAsync<string>("widget.id"));
        Assert.Equal("London", await page.EvaluateAsync<string>("widget.preferences.getItem('city')"));
        Assert.Equal(2, await page.EvaluateAsync<int>("widget.preferences.length"));
        Assert.Null(await page.EvaluateAsync<string?>("widget.preferences.getItem('nope')"));
    }

    [Fact]
    public async Task Remembers_a_changed_preference_after_reload()
    {
        var page = await OpenAsync(await DeployAsync("http://e/prefs-remember"));

        await page.EvaluateAsync("widget.preferences.setItem('city', 'Paris')");
        await page.ReloadAsync();

        Assert.Equal("Paris", await page.EvaluateAsync<string>("widget.preferences.getItem('city')"));
    }

    [Fact]
    public async Task Refuses_to_change_a_read_only_preference()
    {
        var page = await OpenAsync(await DeployAsync("http://e/prefs-readonly"));

        Assert.Equal(
            "NoModificationAllowedError",
            await page.EvaluateAsync<string>(
                "(() => { try { widget.preferences.setItem('mode', 'x'); return 'no error'; } catch (e) { return e.name; } })()"
            )
        );
        await page.EvaluateAsync("widget.preferences.setItem('city', 'Rome'); widget.preferences.clear()");

        Assert.Equal("fixed", await page.EvaluateAsync<string>("widget.preferences.getItem('mode')"));
        Assert.Equal("London", await page.EvaluateAsync<string>("widget.preferences.getItem('city')"));
    }

    [Fact]
    public async Task Works_without_local_storage()
    {
        var slug = await DeployAsync("http://e/prefs-sandboxed");
        server.WriteHostPage(
            "sandboxed.html",
            $"""<iframe id="w" sandbox="allow-scripts" src="/widgt/{slug}/index.html"></iframe>"""
        );
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/sandboxed.html").ToString());
        var frame = page.Frames.Single(f => f.Url.Contains(slug, StringComparison.Ordinal));
        await frame.WaitForLoadStateAsync();

        Assert.Equal(
            "Oslo",
            await frame.EvaluateAsync<string>(
                "widget.preferences.setItem('city', 'Oslo'), widget.preferences.getItem('city')"
            )
        );
    }

    [Fact]
    public async Task World_clocks_shows_the_cities_preference()
    {
        var slug = await server.DeployAsync(Samples.Path("world-clocks"));
        var page = await OpenAsync(slug);
        await Assertions.Expect(page.Locator(".city")).ToHaveTextAsync(["London", "New York", "Tokyo", "Sydney"]);

        await page.EvaluateAsync(
            "widget.preferences.setItem('cities', 'Lima=America/Lima;Nowhere=Not/AZone;Oslo=Europe/Oslo')"
        );
        await page.ReloadAsync();

        await Assertions.Expect(page.Locator(".city")).ToHaveTextAsync(["Lima", "Oslo"]);
    }

    [Fact]
    public async Task World_clocks_follows_the_language()
    {
        var slug = await server.DeployAsync(Samples.Path("world-clocks"));
        // What a French Chrome sends. Folder localization doesn't fall back from fr-FR to fr by itself.
        var page = await browser.NewPageAsync(
            new()
            {
                Locale = "fr-FR",
                ExtraHTTPHeaders = new Dictionary<string, string> { ["Accept-Language"] = "fr-FR,fr;q=0.9" },
            }
        );
        await page.GotoAsync(new Uri(server.BaseAddress, $"widgt/{slug}/index.html").ToString());

        await Assertions.Expect(page.Locator(".city").First).ToHaveTextAsync("Paris");
    }

    [Fact]
    public async Task Two_copies_of_a_widget_keep_each_others_changes()
    {
        var slug = await DeployAsync("http://e/prefs-two-copies");
        var first = await OpenAsync(slug);
        var second = await first.Context.NewPageAsync();
        await second.GotoAsync(first.Url);

        await first.EvaluateAsync("widget.preferences.setItem('city', 'Paris')");
        await second.EvaluateAsync("widget.preferences.setItem('extra', 'kept')");
        await first.ReloadAsync();

        Assert.Equal("Paris", await first.EvaluateAsync<string>("widget.preferences.getItem('city')"));
        Assert.Equal("kept", await first.EvaluateAsync<string>("widget.preferences.getItem('extra')"));
    }
}
