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
}
