// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Microsoft.Playwright;

namespace Widgt.Browser.Tests;

/// <summary>Widgets asking the page that hosts them for something, through <c>widgt.host.request</c>.</summary>
[Collection("browser")]
public class HostRequestTests(LiveServer server, BrowserFixture browser)
{
    private const string PubSub = """<feature name="http://widgt.com/pubsub"/>""";

    /// <summary>Deploys a widget that uses pub/sub, and returns its slug.</summary>
    private async Task<string> DeployWidgetAsync(string id = "http://e/host-requests")
    {
        var path = Path.Combine(server.HostPagesDirectory, Guid.NewGuid().ToString("n") + ".wgt");
        await using (var file = File.Create(path))
            await Widgt.Tests.TestPackages.Simple(id, extra: PubSub).CopyToAsync(file);
        return await server.DeployAsync(path);
    }

    /// <summary>Opens a page framing the widget, after the given script sets up (or doesn't) a broker.</summary>
    private async Task<(IPage Page, IFrame Widget)> HostAsync(string slug, string setup, string? frameUrl = null)
    {
        var name = Guid.NewGuid().ToString("n") + ".html";
        var src = WebUtility.HtmlEncode(frameUrl ?? $"/widgt/{slug}/index.html");
        server.WriteHostPage(
            name,
            $$"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>Host</title>
            <script src="/widgt/_host/pubsub.js"></script>
            <script>{{setup}}</script>
            </head><body>
            <iframe data-widgt="{{WebUtility.HtmlEncode(
                slug
            )}}" src="{{src}}" sandbox="allow-scripts allow-same-origin"></iframe>
            </body></html>
            """
        );
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + name).ToString());
        var frame = await (await page.WaitForSelectorAsync("iframe"))!.ContentFrameAsync();
        await frame!.WaitForFunctionAsync("window.widgt && window.widgt.host");
        return (page, frame);
    }

    /// <summary>Runs a request in the widget: "ok: {json}" when it resolves, "error: {message}" when it rejects.</summary>
    private static Task<string> RequestAsync(IFrame widget, string call, int? timeoutMs = null) =>
        widget.EvaluateAsync<string>(
            $$"""
            async () => {
              {{(timeoutMs is { } ms ? $"widgt.host.timeoutMs = {ms};" : "")}}
              try { return "ok: " + JSON.stringify(await {{call}}); }
              catch (error) { return "error: " + error.message; }
            }
            """
        );

    [Fact]
    public async Task A_handled_request_gets_its_result()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(slug, """WidgtPubSub.createBroker().handle("echo", p => p);""");

        Assert.Equal("""ok: {"a":1}""", await RequestAsync(widget, """widgt.host.request("echo", { a: 1 })"""));
    }

    [Fact]
    public async Task A_handler_can_answer_later_and_knows_who_asked()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(
            slug,
            """
            WidgtPubSub.createBroker().handle("who", (p, { widget, frame }) =>
              new Promise(resolve => setTimeout(() => resolve(widget + " " + frame.tagName), 50)));
            """
        );

        Assert.Equal($"ok: \"{slug} IFRAME\"", await RequestAsync(widget, """widgt.host.request("who")"""));
    }

    [Fact]
    public async Task An_unknown_method_is_an_error()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(slug, "WidgtPubSub.createBroker();");

        Assert.Equal("""error: No handler for "nope".""", await RequestAsync(widget, """widgt.host.request("nope")"""));
    }

    [Fact]
    public async Task A_throwing_handler_is_an_error()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(
            slug,
            """WidgtPubSub.createBroker().handle("boom", () => { throw new Error("It broke."); });"""
        );

        Assert.Equal("error: It broke.", await RequestAsync(widget, """widgt.host.request("boom")"""));
    }

    [Fact]
    public async Task A_refused_request_is_an_error()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(
            slug,
            """
            WidgtPubSub.createBroker({ allow: r => !(r.action === "request" && r.method === "echo") })
              .handle("echo", p => p);
            """
        );

        Assert.Equal(
            """error: The host refused "echo".""",
            await RequestAsync(widget, """widgt.host.request("echo")""")
        );
    }

    [Fact]
    public async Task A_replaced_handler_answers_and_an_unregistered_one_does_not()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(
            slug,
            """
            const broker = WidgtPubSub.createBroker();
            broker.handle("v", () => 1);
            const second = broker.handle("v", () => 2);
            broker.handle("gone", () => 3)();
            """
        );

        Assert.Equal("ok: 2", await RequestAsync(widget, """widgt.host.request("v")"""));
        Assert.Equal("""error: No handler for "gone".""", await RequestAsync(widget, """widgt.host.request("gone")"""));
    }

    [Fact]
    public async Task Requests_time_out()
    {
        // A host page without a broker that answers requests, as with an older pubsub.js.
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(slug, "");

        Assert.Equal(
            "error: The host did not answer echo.",
            await RequestAsync(widget, """widgt.host.request("echo")""", timeoutMs: 200)
        );
    }

    [Fact]
    public async Task A_frame_on_another_origin_is_not_answered()
    {
        // The frame's src is on this server's other name, so its origin is not the one the broker expects.
        var slug = await DeployWidgetAsync();
        var other = new UriBuilder(server.BaseAddress)
        {
            Host = server.BaseAddress.Host == "localhost" ? "127.0.0.1" : "localhost",
            Path = $"/widgt/{slug}/index.html",
        }.Uri;
        var (page, widget) = await HostAsync(slug, """WidgtPubSub.createBroker().handle("echo", p => p);""");
        await page.EvaluateAsync(
            """url => { document.querySelector("iframe").contentWindow.location = url; }""",
            other.ToString()
        );
        await widget.WaitForURLAsync(other.ToString());
        await widget.WaitForFunctionAsync("window.widgt && window.widgt.host");

        Assert.Equal(
            "error: The host did not answer echo.",
            await RequestAsync(widget, """widgt.host.request("echo", 1)""", timeoutMs: 500)
        );
    }

    [Fact]
    public async Task A_widget_on_its_own_is_told_at_once()
    {
        var slug = await DeployWidgetAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, $"widgt/{slug}/index.html").ToString());
        await page.WaitForFunctionAsync("window.widgt && window.widgt.host");

        Assert.Equal(
            "error: This widget is not on a Widgt host page.",
            await RequestAsync(page.MainFrame, """widgt.host.request("echo")""")
        );
    }

    // ---- The built-in handlers of <widgt-widget> ----

    /// <summary>Opens a page holding the given component markup, and returns each component's widget frame.</summary>
    private async Task<(IPage Page, IFrame[] Widgets)> ComponentsAsync(params string[] tags)
    {
        var name = Guid.NewGuid().ToString("n") + ".html";
        server.WriteHostPage(
            name,
            $$"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>Host</title>
            <script>
              window.resizes = [];
              document.addEventListener("widgt-resize", e => window.resizes.push(e.detail));
            </script>
            <script src="/widgt/_host/widgt-widget.js"></script>
            </head><body>{{string.Join("\n", tags)}}</body></html>
            """
        );
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + name).ToString());
        var frames = new IFrame[tags.Length];
        for (var i = 0; i < tags.Length; i++)
        {
            var element = await page.Locator("widgt-widget").Nth(i).Locator("iframe").ElementHandleAsync();
            frames[i] = (await element.ContentFrameAsync())!;
            await frames[i].WaitForFunctionAsync("window.widgt && window.widgt.host");
        }
        return (page, frames);
    }

    private string Component(string slug, string extra = "") =>
        $"""<widgt-widget server="{WebUtility.HtmlEncode(server.BaseAddress.ToString())}" slug="{WebUtility.HtmlEncode(slug)}" width="300" height="200" {extra}></widgt-widget>""";

    private static async Task<(double Width, double Height)> SizeAsync(IPage page, int index = 0)
    {
        var box = await page.Locator("widgt-widget").Nth(index).Locator("iframe").BoundingBoxAsync();
        return (box!.Width, box.Height);
    }

    [Fact]
    public async Task Resize_changes_the_frame()
    {
        var slug = await DeployWidgetAsync("http://e/host-resize");
        var (page, widgets) = await ComponentsAsync(Component(slug));

        var result = await RequestAsync(widgets[0], "widgt.host.resize({ width: 500, height: 240 })");

        Assert.Equal("""ok: {"width":500,"height":240}""", result);
        Assert.Equal((500, 240), await SizeAsync(page));
        Assert.Equal(
            """[{"width":500,"height":240}]""",
            await page.EvaluateAsync<string>("JSON.stringify(window.resizes)")
        );
    }

    [Fact]
    public async Task Resize_is_clamped()
    {
        var slug = await DeployWidgetAsync("http://e/host-clamp");
        var (page, widgets) = await ComponentsAsync(Component(slug, """max-height="300" min-width="120" """));

        var result = await RequestAsync(widgets[0], "widgt.host.resize({ width: 10, height: 1000.6 })");

        Assert.Equal("""ok: {"width":120,"height":300}""", result);
        Assert.Equal((120, 300), await SizeAsync(page));
    }

    [Fact]
    public async Task Resize_keeps_a_dimension_it_was_not_given()
    {
        var slug = await DeployWidgetAsync("http://e/host-keep");
        var (_, widgets) = await ComponentsAsync(Component(slug));

        Assert.Equal(
            """ok: {"width":300,"height":260}""",
            await RequestAsync(widgets[0], "widgt.host.resize({ height: 260 })")
        );
    }

    [Fact]
    public async Task Many_resizes_at_once_are_applied_once_and_all_answered()
    {
        var slug = await DeployWidgetAsync("http://e/host-many");
        var (page, widgets) = await ComponentsAsync(Component(slug));

        var results = await widgets[0]
            .EvaluateAsync<string>(
                """
                async () => JSON.stringify(await Promise.all(
                  Array.from({ length: 100 }, (_, i) => widgt.host.resize({ height: 100 + i }))))
                """
            );

        var sizes = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement[]>(results)!;
        Assert.Equal(100, sizes.Length);
        Assert.All(sizes, s => Assert.Equal(199, s.GetProperty("height").GetInt32()));
        Assert.InRange(await page.EvaluateAsync<int>("window.resizes.length"), 1, 3);
        Assert.Equal((300, 199), await SizeAsync(page));
    }

    [Fact]
    public async Task Each_component_resizes_its_own_frame()
    {
        var first = await DeployWidgetAsync("http://e/host-first");
        var second = await DeployWidgetAsync("http://e/host-second");
        var (page, widgets) = await ComponentsAsync(Component(first), Component(second));

        await RequestAsync(widgets[1], "widgt.host.resize({ width: 410 })");

        Assert.Equal((300, 200), await SizeAsync(page, 0));
        Assert.Equal((410, 200), await SizeAsync(page, 1));
    }

    [Fact]
    public async Task A_frame_outside_a_component_cannot_be_resized()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(slug, "", frameUrl: null);
        // The plain host page has no component script: load it now, so its broker answers.
        await widget.Page.AddScriptTagAsync(new() { Url = "/widgt/_host/widgt-widget.js" });

        Assert.Equal(
            "error: Only a widget in a <widgt-widget> element can be resized.",
            await RequestAsync(widget, "widgt.host.resize({ width: 400 })")
        );
    }

    [Fact]
    public async Task Open_link_opens_a_tab()
    {
        var slug = await DeployWidgetAsync("http://e/host-link");
        var (page, widgets) = await ComponentsAsync(Component(slug));
        var target = new Uri(server.BaseAddress, "test-host/opened.html").ToString();
        server.WriteHostPage("opened.html", "<!DOCTYPE html><title>Opened</title>");

        // A widget opens links on its own click: the click gives its element focus.
        await page.Locator("widgt-widget").Locator("iframe").ClickAsync();
        var opened = page.Context.WaitForPageAsync();
        var result = await RequestAsync(
            widgets[0],
            $"widgt.host.openLink({System.Text.Json.JsonSerializer.Serialize(target)})"
        );

        Assert.Equal("ok: undefined", result);
        var tab = await opened;
        await tab.WaitForURLAsync(target);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    [InlineData("/relative")]
    [InlineData(" https://example.com/")]
    [InlineData("file:///etc/passwd")]
    public async Task Open_link_refuses_anything_but_http_and_https(string url)
    {
        var slug = await DeployWidgetAsync("http://e/host-refuse");
        var (_, widgets) = await ComponentsAsync(Component(slug));

        Assert.Equal(
            "error: Only http and https links can be opened.",
            await RequestAsync(widgets[0], $"widgt.host.openLink({System.Text.Json.JsonSerializer.Serialize(url)})")
        );
    }

    [Fact]
    public async Task Theme_follows_the_attribute()
    {
        var slug = await DeployWidgetAsync("http://e/host-theme");
        var (page, widgets) = await ComponentsAsync(Component(slug, """theme="light" accent="#3366ff" """));
        await widgets[0]
            .EvaluateAsync(
                "() => { window.themes = []; widgt.pubsub.subscribe('host.theme', t => window.themes.push(t)); }"
            );
        Assert.Equal(
            """ok: {"scheme":"light","accent":"#3366ff"}""",
            await RequestAsync(widgets[0], "widgt.host.theme()")
        );

        await page.Locator("widgt-widget").EvaluateAsync("e => e.setAttribute('theme', 'dark')");

        await widgets[0].WaitForFunctionAsync("window.themes.length > 0");
        Assert.Equal(
            """[{"scheme":"dark","accent":"#3366ff"}]""",
            await widgets[0].EvaluateAsync<string>("JSON.stringify(window.themes)")
        );
        Assert.Equal(
            """ok: {"scheme":"dark","accent":"#3366ff"}""",
            await RequestAsync(widgets[0], "widgt.host.theme()")
        );
    }

    [Fact]
    public async Task Theme_without_the_attribute_follows_the_browser()
    {
        var slug = await DeployWidgetAsync("http://e/host-scheme");
        var (page, widgets) = await ComponentsAsync(Component(slug));

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        Assert.Equal("""ok: {"scheme":"dark"}""", await RequestAsync(widgets[0], "widgt.host.theme()"));
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        Assert.Equal("""ok: {"scheme":"light"}""", await RequestAsync(widgets[0], "widgt.host.theme()"));
    }

    [Fact]
    public async Task The_messages_sample_grows_with_its_log()
    {
        var messages = await server.DeployAsync(Samples.Path("messages"));
        var (page, _) = await ComponentsAsync(Component(messages, """height="320" """));

        await page.EvaluateAsync("() => { for (let i = 0; i < 40; i++) WidgtHost.broker.publish('test.note', i); }");

        await page.WaitForFunctionAsync("window.resizes.length > 0");
        var (_, height) = await SizeAsync(page);
        Assert.InRange(height, 321, 480);
    }

    [Fact]
    public async Task The_life_sample_follows_the_theme()
    {
        var life = await server.DeployAsync(Samples.Path("life"));
        var (page, widgets) = await ComponentsAsync(Component(life, """theme="light" """));

        await widgets[0].WaitForFunctionAsync("document.documentElement.dataset.scheme === 'light'");
        await page.Locator("widgt-widget").EvaluateAsync("e => e.setAttribute('theme', 'dark')");
        await widgets[0].WaitForFunctionAsync("document.documentElement.dataset.scheme === 'dark'");
    }

    // ---- Review fixes ----

    [Fact]
    public async Task A_widget_cannot_publish_on_a_host_topic()
    {
        var a = await DeployWidgetAsync("http://e/host-spoofer");
        var b = await DeployWidgetAsync("http://e/host-listener");
        var (page, widgets) = await ComponentsAsync(Component(a), Component(b, """theme="light" """));
        await widgets[1]
            .EvaluateAsync(
                "() => { window.themes = []; widgt.pubsub.subscribe('host.theme', t => window.themes.push(t)); }"
            );

        await widgets[0].EvaluateAsync("() => widgt.pubsub.publish('host.theme', { scheme: 'fake' })");
        await page.Locator("widgt-widget").First.EvaluateAsync("e => e.setAttribute('theme', 'dark')");
        await widgets[1].WaitForFunctionAsync("window.themes.length > 0");

        Assert.DoesNotContain("fake", await widgets[1].EvaluateAsync<string>("JSON.stringify(window.themes)"));
    }

    [Fact]
    public async Task Open_link_needs_the_widget_to_have_focus()
    {
        var slug = await DeployWidgetAsync("http://e/host-unfocused");
        var (_, widgets) = await ComponentsAsync(Component(slug));

        Assert.Equal(
            "error: A widget can only open a link while it has focus.",
            await RequestAsync(widgets[0], """widgt.host.openLink("https://example.com/")""")
        );
    }

    [Fact]
    public async Task Open_link_needs_a_sandbox_that_allows_popups()
    {
        var slug = await DeployWidgetAsync("http://e/host-nopopups");
        var (page, widgets) = await ComponentsAsync(Component(slug, """sandbox="allow-scripts allow-same-origin" """));
        await page.Locator("widgt-widget").Locator("iframe").ClickAsync();

        Assert.Equal(
            "error: This widget's sandbox does not allow it to open links.",
            await RequestAsync(widgets[0], """widgt.host.openLink("https://example.com/")""")
        );
    }

    [Fact]
    public async Task Open_link_from_a_frame_outside_a_component_is_refused()
    {
        var slug = await DeployWidgetAsync();
        var (_, widget) = await HostAsync(slug, "");
        await widget.Page.AddScriptTagAsync(new() { Url = "/widgt/_host/widgt-widget.js" });

        Assert.Equal(
            "error: Only a widget in a <widgt-widget> element can open links.",
            await RequestAsync(widget, """widgt.host.openLink("https://example.com/")""")
        );
    }

    [Fact]
    public async Task Resize_is_limited_to_the_window_by_default()
    {
        var slug = await DeployWidgetAsync("http://e/host-huge");
        var (page, widgets) = await ComponentsAsync(Component(slug));
        var window = await page.EvaluateAsync<int[]>("[innerWidth, innerHeight]");

        var result = await RequestAsync(widgets[0], "widgt.host.resize({ width: 1e7, height: 1e7 })");

        Assert.Equal($$"""ok: {"width":{{window[0]}},"height":{{window[1]}}}""", result);
    }

    [Fact]
    public async Task A_new_widget_forgets_the_size_the_last_one_asked_for()
    {
        var first = await DeployWidgetAsync("http://e/host-asker");
        var second = await DeployWidgetAsync("http://e/host-next");
        var (page, widgets) = await ComponentsAsync(Component(first));
        await RequestAsync(widgets[0], "widgt.host.resize({ height: 400 })");

        await page.Locator("widgt-widget").EvaluateAsync($"e => e.setAttribute('slug', '{second}')");

        await Microsoft
            .Playwright.Assertions.Expect(page.Locator("widgt-widget").Locator("iframe"))
            .ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex(second));
        Assert.Equal((300, 200), await SizeAsync(page));
    }

    [Fact]
    public async Task A_height_request_leaves_the_width_to_the_attribute()
    {
        var slug = await DeployWidgetAsync("http://e/host-height");
        var (page, widgets) = await ComponentsAsync(Component(slug));
        await RequestAsync(widgets[0], "widgt.host.resize({ height: 260 })");

        await page.Locator("widgt-widget").EvaluateAsync("e => e.setAttribute('height', '210')");
        await page.Locator("widgt-widget").EvaluateAsync("e => e.setAttribute('width', '350')");

        Assert.Equal((350, 210), await SizeAsync(page));
    }
}
