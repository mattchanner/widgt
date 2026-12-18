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

    private async Task GotoHostAsync(IPage page, string body)
    {
        var name = Guid.NewGuid().ToString("n") + ".html";
        server.WriteHostPage(
            name,
            $$"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>Host</title>
            <script>
              window.events = [];
              for (const type of ["widgt-load", "widgt-updated", "widgt-removed", "widgt-error"])
                document.addEventListener(type, e => window.events.push({ type }));
            </script>
            <script src="/widgt/_host/widgt-widget.js"></script>
            </head><body>{{body}}</body></html>
            """
        );
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + name).ToString());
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

    private async Task<string> DeployPageAsync(string id, string body)
    {
        var path = Path.Combine(server.HostPagesDirectory, Guid.NewGuid().ToString("n") + ".wgt");
        await using (var file = File.Create(path))
            await Widgt.Tests.TestPackages.Simple(id, body: body).CopyToAsync(file);
        return await server.DeployAsync(path);
    }

    [Fact]
    public async Task Reloads_when_the_widget_is_redeployed()
    {
        var slug = await DeployPageAsync("http://e/host-reload", "<p>first</p>");
        var page = await HostAsync(Tag(slug));
        await WaitForEventAsync(page, "widgt-load");
        await page.WaitForFunctionAsync("document.querySelector('widgt-widget').liveConnected === true");

        await DeployPageAsync("http://e/host-reload", "<p>second</p>");

        await WaitForEventAsync(page, "widgt-updated");
        await Expect(Frame(page)).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex("[?&]v="));
        await Expect(page.Locator("widgt-widget").FrameLocator("iframe").Locator("p")).ToHaveTextAsync("second");
    }

    [Fact]
    public async Task Shows_a_note_when_the_widget_is_removed()
    {
        var slug = await DeployPageAsync("http://e/host-removed", "<p>here</p>");
        var page = await HostAsync(Tag(slug));
        await WaitForEventAsync(page, "widgt-load");
        await page.WaitForFunctionAsync("document.querySelector('widgt-widget').liveConnected === true");

        using (var http = new HttpClient { BaseAddress = server.BaseAddress })
            (await http.DeleteAsync($"api/widgt/{slug}")).EnsureSuccessStatusCode();

        await WaitForEventAsync(page, "widgt-removed");
        await Expect(page.Locator("widgt-widget")).ToContainTextAsync("This widget was removed");
        await Expect(Frame(page)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Live_false_does_not_reload()
    {
        var slug = await DeployPageAsync("http://e/host-still", "<p>first</p>");
        var page = await HostAsync(Tag(slug, """live="false" """));
        await WaitForEventAsync(page, "widgt-load");

        // A live element on the same page proves the event arrived.
        await page.EvaluateAsync(
            $$"""
            () => {
              const other = document.createElement("widgt-widget");
              other.setAttribute("server", {{System.Text.Json.JsonSerializer.Serialize(
                server.BaseAddress.ToString()
            )}});
              other.setAttribute("slug", {{System.Text.Json.JsonSerializer.Serialize(slug)}});
              other.id = "live";
              document.body.append(other);
            }
            """
        );
        await page.WaitForFunctionAsync("document.getElementById('live').liveConnected === true");
        await DeployPageAsync("http://e/host-still", "<p>second</p>");
        await Expect(page.Locator("#live").FrameLocator("iframe").Locator("p")).ToHaveTextAsync("second");

        await Expect(page.Locator("widgt-widget").First.FrameLocator("iframe").Locator("p")).ToHaveTextAsync("first");
        await Expect(Frame(page)).Not.ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex("[?&]v="));
    }

    [Fact]
    public async Task Widgets_in_components_can_message_each_other()
    {
        var life = await server.DeployAsync(Samples.Path("life"));
        var messages = await server.DeployAsync(Samples.Path("messages"));
        var page = await HostAsync(Tag(life) + Tag(messages, """width="400" height="420" """));

        var lifeFrame = page.Locator("widgt-widget").Nth(0).FrameLocator("iframe");
        var log = page.Locator("widgt-widget").Nth(1).FrameLocator("iframe").Locator("#log li");
        await Expect(lifeFrame.Locator("#random")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(500);
        await lifeFrame.Locator("#random").ClickAsync();

        await Expect(log.Last).ToContainTextAsync("life.state");
    }

    [Fact]
    public async Task A_removed_widget_comes_back_when_deployed_again()
    {
        var slug = await DeployPageAsync("http://e/host-back", "<p>first</p>");
        var page = await HostAsync(Tag(slug));
        await page.WaitForFunctionAsync("document.querySelector('widgt-widget').liveConnected === true");
        using (var http = new HttpClient { BaseAddress = server.BaseAddress })
            (await http.DeleteAsync($"api/widgt/{slug}")).EnsureSuccessStatusCode();
        await WaitForEventAsync(page, "widgt-removed");

        await DeployPageAsync("http://e/host-back", "<p>again</p>");

        await Expect(page.Locator("widgt-widget").FrameLocator("iframe").Locator("p")).ToHaveTextAsync("again");
    }

    [Fact]
    public async Task An_unknown_widget_appears_when_deployed()
    {
        var page = await HostAsync(Tag("e-host-later"));
        await WaitForEventAsync(page, "widgt-error");
        await page.WaitForFunctionAsync("document.querySelector('widgt-widget').liveConnected === true");

        await DeployPageAsync("http://e/host-later", "<p>arrived</p>");

        await Expect(page.Locator("widgt-widget").FrameLocator("iframe").Locator("p")).ToHaveTextAsync("arrived");
    }

    [Fact]
    public async Task Catches_up_after_the_connection_drops()
    {
        var slug = await DeployPageAsync("http://e/host-dropped", "<p>before</p>");
        var page = await browser.NewPageAsync();
        var sockets = new List<IWebSocketRoute>();
        await page.RouteWebSocketAsync("**/hubs/widgt**", ws =>
        {
            ws.ConnectToServer();
            lock (sockets)
                sockets.Add(ws);
        });
        var down = false;
        await page.RouteAsync("**/hubs/widgt/negotiate**", route => down ? route.AbortAsync() : route.ContinueAsync());
        await GotoHostAsync(page, Tag(slug));
        await page.WaitForFunctionAsync("document.querySelector('widgt-widget').liveConnected === true");

        // The server goes away for longer than SignalR's own reconnect attempts, and a redeploy happens meanwhile.
        down = true;
        IWebSocketRoute[] open;
        lock (sockets)
            open = [.. sockets];
        foreach (var ws in open)
            await ws.CloseAsync();
        await page.WaitForFunctionAsync("document.querySelector('widgt-widget').liveConnected === false");
        await DeployPageAsync("http://e/host-dropped", "<p>after</p>");
        await page.WaitForTimeoutAsync(4000);
        down = false;

        await Expect(page.Locator("widgt-widget").FrameLocator("iframe").Locator("p"))
            .ToHaveTextAsync("after", new() { Timeout = 30000 });
    }

    [Fact]
    public async Task Goes_live_when_the_server_comes_back()
    {
        var slug = await DeployPageAsync("http://e/host-late-hub", "<p>one</p>");
        var page = await browser.NewPageAsync();
        var down = true;
        await page.RouteAsync("**/hubs/widgt/negotiate**", route => down ? route.AbortAsync() : route.ContinueAsync());
        await GotoHostAsync(page, Tag(slug));
        await WaitForEventAsync(page, "widgt-load");
        await page.WaitForTimeoutAsync(1500);
        down = false;

        await page.WaitForFunctionAsync(
            "document.querySelector('widgt-widget').liveConnected === true",
            null,
            new() { Timeout = 30000 }
        );
        await DeployPageAsync("http://e/host-late-hub", "<p>two</p>");
        await Expect(page.Locator("widgt-widget").FrameLocator("iframe").Locator("p")).ToHaveTextAsync("two");
    }
}
