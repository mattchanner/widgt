// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Widgt.Browser.Tests;

[Collection("browser")]
public class HostComponentTests(LiveServer server, BrowserFixture browser)
{
    /// <summary>Opens a host page holding the given markup after the component's script.</summary>
    private async Task<IPage> HostAsync(string body)
    {
        var name = Guid.NewGuid().ToString("n") + ".html";
        server.WriteHostPage(
            name,
            $$"""
            <!DOCTYPE html>
            <html>
            <head><meta charset="utf-8"><title>Host</title>
            <script>
              window.events = [];
              for (const type of ["widgt-load", "widgt-updated", "widgt-removed", "widgt-error"])
                document.addEventListener(type, e => window.events.push({ type, message: e.detail && e.detail.message }));
            </script>
            <script src="/widgt/_host/widgt-widget.js"></script>
            </head>
            <body>{{body}}</body>
            </html>
            """
        );
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + name).ToString());
        return page;
    }

    private string Tag(string slug, string extra = "") =>
        $"""<widgt-widget server="{WebUtility.HtmlEncode(server.BaseAddress.ToString())}" slug="{WebUtility.HtmlEncode(slug)}" {extra}></widgt-widget>""";

    private static ILocator Frame(IPage page, int index = 0) =>
        page.Locator("widgt-widget").Nth(index).Locator("iframe");

    private static Task WaitForEventAsync(IPage page, string type) =>
        page.WaitForFunctionAsync($"window.events.some(e => e.type === '{type}')");

    [Fact]
    public async Task Sizes_the_frame_from_the_manifest()
    {
        var slug = await server.DeployAsync(Samples.Path("life"));
        var page = await HostAsync(Tag(slug));
        await WaitForEventAsync(page, "widgt-load");

        var box = await Frame(page).BoundingBoxAsync();
        Assert.Equal(320, box!.Width, 0.5);
        Assert.Equal(360, box.Height, 0.5);
    }

    [Fact]
    public async Task Attributes_override_the_size()
    {
        var slug = await server.DeployAsync(Samples.Path("life"));
        var page = await HostAsync(Tag(slug, """width="400" height="300" """));
        await WaitForEventAsync(page, "widgt-load");

        var box = await Frame(page).BoundingBoxAsync();
        Assert.Equal(400, box!.Width, 0.5);
        Assert.Equal(300, box.Height, 0.5);
    }

    [Fact]
    public async Task Inserts_the_language_into_the_url()
    {
        var slug = await server.DeployAsync(Samples.Path("life"));
        var page = await HostAsync(Tag(slug, """lang="fr" """));

        await Expect(Frame(page))
            .ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex($"/{slug}/locales/fr/"));
    }

    [Fact]
    public async Task Sandboxes_the_frame_by_default()
    {
        var slug = await server.DeployAsync(Samples.Path("life"));
        var page = await HostAsync(Tag(slug));

        await Expect(Frame(page))
            .ToHaveAttributeAsync("sandbox", "allow-scripts allow-same-origin allow-forms allow-popups");
    }

    [Fact]
    public async Task Reports_an_unknown_slug()
    {
        var page = await HostAsync(Tag("e-no-such-widget"));

        await WaitForEventAsync(page, "widgt-error");
        await Expect(page.Locator("widgt-widget")).ToContainTextAsync("No widget called");
    }

    [Fact]
    public async Task Changing_the_slug_shows_the_other_widget()
    {
        var life = await server.DeployAsync(Samples.Path("life"));
        var proverbs = await server.DeployAsync(Samples.Path("proverbs"));
        var page = await HostAsync(Tag(life));
        await Expect(Frame(page)).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex($"/{life}/"));

        await page.Locator("widgt-widget").EvaluateAsync($"e => e.setAttribute('slug', '{proverbs}')");

        await Expect(Frame(page))
            .ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex($"/{proverbs}/"));
    }
}
