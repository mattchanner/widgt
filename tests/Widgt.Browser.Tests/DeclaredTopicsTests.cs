// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Microsoft.Playwright;

namespace Widgt.Browser.Tests;

/// <summary>The broker enforcing the topics widgets declare in config.xml.</summary>
[Collection("browser")]
public class DeclaredTopicsTests(LiveServer server, BrowserFixture browser)
{
    private static string Feature(string parameters) =>
        $"""<feature name="http://widgt.com/pubsub">{parameters}</feature>""";

    private async Task<string> DeployAsync(string id, string feature)
    {
        var path = Path.Combine(server.HostPagesDirectory, Guid.NewGuid().ToString("n") + ".wgt");
        await using (var file = File.Create(path))
            await Widgt.Tests.TestPackages.Simple(id, extra: feature).CopyToAsync(file);
        return await server.DeployAsync(path);
    }

    /// <summary>A publisher of a.*, a subscriber to a.x, and an unrestricted widget, on one page.</summary>
    private async Task<(IPage Page, string PublisherSlug, IFrame Publisher, IFrame Subscriber, IFrame Free)> PageAsync()
    {
        var unique = Guid.NewGuid().ToString("n")[..8];
        var publisher = await DeployAsync(
            $"http://e/pub-{unique}",
            Feature("""<param name="publishes" value="a.*"/>""")
        );
        var subscriber = await DeployAsync(
            $"http://e/sub-{unique}",
            Feature("""<param name="subscribes" value="a.x"/>""")
        );
        var free = await DeployAsync($"http://e/free-{unique}", Feature(""));

        var name = Guid.NewGuid().ToString("n") + ".html";
        var root = WebUtility.HtmlEncode(server.BaseAddress.ToString());
        server.WriteHostPage(
            name,
            $$"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>Host</title>
            <script src="/widgt/_host/pubsub.js"></script>
            <script src="/widgt/_host/widgt-widget.js"></script>
            </head><body>
            <widgt-widget server="{{root}}" slug="{{publisher}}"></widgt-widget>
            <widgt-widget server="{{root}}" slug="{{subscriber}}"></widgt-widget>
            <widgt-widget server="{{root}}" slug="{{free}}"></widgt-widget>
            </body></html>
            """
        );
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + name).ToString());
        var frames = new IFrame[3];
        for (var i = 0; i < 3; i++)
        {
            var handle = await page.Locator("widgt-widget").Nth(i).Locator("iframe").ElementHandleAsync();
            frames[i] = (await handle.ContentFrameAsync())!;
            await frames[i].WaitForFunctionAsync("window.widgt && window.widgt.pubsub");
            await frames[i].EvaluateAsync("() => { window.got = []; }");
        }
        return (page, publisher, frames[0], frames[1], frames[2]);
    }

    private static async Task SubscribeAsync(IFrame frame, string topic)
    {
        await frame.EvaluateAsync(
            "topic => widgt.pubsub.subscribe(topic, (data, m) => window.got.push(m && m.topic ? m.topic + '=' + data : String(data)))",
            topic
        );
        await frame.WaitForTimeoutAsync(200);
    }

    private static Task PublishAsync(IFrame frame, string topic, string data) =>
        frame.EvaluateAsync("([topic, data]) => widgt.pubsub.publish(topic, data)", new[] { topic, data });

    private static async Task<string[]> GotAsync(IFrame frame, int atLeast)
    {
        await frame.WaitForFunctionAsync($"window.got.length >= {atLeast}");
        await frame.WaitForTimeoutAsync(200);
        return await frame.EvaluateAsync<string[]>("() => window.got.map(String)");
    }

    [Fact]
    public async Task Declared_messages_flow()
    {
        var (_, _, publisher, subscriber, _) = await PageAsync();
        await SubscribeAsync(subscriber, "a.x");

        await PublishAsync(publisher, "a.x", "1");

        Assert.Single(await GotAsync(subscriber, 1), g => g.Contains('1'));
    }

    [Fact]
    public async Task Undeclared_publish_is_dropped()
    {
        var (_, _, publisher, _, free) = await PageAsync();
        await SubscribeAsync(free, "*");

        await PublishAsync(publisher, "b.x", "dropped");
        await PublishAsync(publisher, "a.x", "kept");

        var got = await GotAsync(free, 1);
        Assert.Single(got);
        Assert.Contains("kept", got[0]);
    }

    [Fact]
    public async Task Undeclared_subscribe_is_refused()
    {
        var (_, _, publisher, subscriber, _) = await PageAsync();
        await SubscribeAsync(subscriber, "a.y");
        await SubscribeAsync(subscriber, "*");

        await PublishAsync(publisher, "a.y", "refused");
        await PublishAsync(publisher, "a.x", "refused too");
        await SubscribeAsync(subscriber, "a.x");
        await PublishAsync(publisher, "a.x", "allowed");

        // The widget's own "*" handler also sees the one a.x message the broker delivers.
        var got = await GotAsync(subscriber, 1);
        Assert.All(got, g => Assert.Equal("a.x=allowed", g));
    }

    [Fact]
    public async Task Undeclared_widgets_are_unrestricted()
    {
        var (_, _, _, subscriber, free) = await PageAsync();
        await SubscribeAsync(subscriber, "z.z");
        await SubscribeAsync(free, "q");

        // The subscriber may not publish at all; the unrestricted widget may publish anything.
        await PublishAsync(subscriber, "q", "from restricted");
        await PublishAsync(free, "q", "ignored by self");
        await SubscribeAsync(subscriber, "a.x");
        await PublishAsync(free, "a.x", "from free");

        var got = await GotAsync(subscriber, 1);
        Assert.Single(got);
        Assert.Contains("from free", got[0]);
        Assert.Empty(await free.EvaluateAsync<string[]>("() => window.got.map(String)"));
    }

    [Fact]
    public async Task Refusals_are_logged_once()
    {
        var (page, publisherSlug, publisher, _, _) = await PageAsync();
        var warnings = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Console += (_, message) => warnings.Enqueue(message.Text);

        await PublishAsync(publisher, "b.x", "1");
        await PublishAsync(publisher, "b.x", "2");
        await page.WaitForTimeoutAsync(500);

        var expected = $"Widgt pub/sub: {publisherSlug} may not publish \"b.x\" (not declared in config.xml).";
        Assert.Single(warnings, w => w == expected);
    }

    [Fact]
    public async Task A_bare_broker_takes_declarations_from_the_page()
    {
        var slug = await DeployAsync("http://e/bare-" + Guid.NewGuid().ToString("n")[..8], Feature(""));
        var name = Guid.NewGuid().ToString("n") + ".html";
        server.WriteHostPage(
            name,
            $$"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>Host</title>
            <script src="/widgt/_host/pubsub.js"></script>
            <script>
              window.heard = [];
              const broker = WidgtPubSub.createBroker({
                declarations: widget => widget === "{{slug}}" ? { publishes: ["ok.*"], subscribes: [], restricted: true } : null,
              });
              broker.subscribe("*", (data, m) => window.heard.push(m.topic));
            </script>
            </head><body>
            <iframe data-widgt="{{slug}}" src="/widgt/{{slug}}/index.html" sandbox="allow-scripts allow-same-origin"></iframe>
            </body></html>
            """
        );
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + name).ToString());
        var frame = (await (await page.WaitForSelectorAsync("iframe"))!.ContentFrameAsync())!;
        await frame.WaitForFunctionAsync("window.widgt && window.widgt.pubsub");

        await PublishAsync(frame, "no.x", "1");
        await PublishAsync(frame, "ok.x", "2");
        await page.WaitForFunctionAsync("window.heard.length >= 1");
        await page.WaitForTimeoutAsync(200);

        Assert.Equal(["ok.x"], await page.EvaluateAsync<string[]>("() => window.heard"));
    }
}
