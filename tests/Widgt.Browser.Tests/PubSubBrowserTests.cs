// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Playwright;

namespace Widgt.Browser.Tests;

[Collection("browser")]
public class PubSubBrowserTests(LiveServer server, BrowserFixture browser)
{
    [Fact]
    public async Task A_widget_receives_another_widgets_message()
    {
        var (page, life, messages) = await OpenLifeAndMessagesAsync("pubsub-receive.html");

        var log = page.FrameLocator($"iframe[data-widgt='{messages}']").Locator("#log li");
        await page.FrameLocator($"iframe[data-widgt='{life}']").Locator("#random").ClickAsync();
        await Assertions.Expect(log.Last).ToContainTextAsync("life.state");
    }

    [Fact]
    public async Task A_command_from_one_widget_controls_another()
    {
        var (page, life, messages) = await OpenLifeAndMessagesAsync("pubsub-command.html");
        var lifeFrame = page.FrameLocator($"iframe[data-widgt='{life}']");
        var messagesFrame = page.FrameLocator($"iframe[data-widgt='{messages}']");

        await messagesFrame.Locator("#topic").FillAsync("life.command");
        await messagesFrame.Locator("#data").FillAsync("play");
        await messagesFrame.Locator("#send button[type=submit]").ClickAsync();
        await Assertions.Expect(lifeFrame.Locator("#play")).ToHaveTextAsync("Pause");

        await messagesFrame.Locator("#data").FillAsync("pause");
        await messagesFrame.Locator("#send button[type=submit]").ClickAsync();
        await Assertions.Expect(lifeFrame.Locator("#play")).ToHaveTextAsync("Play");
    }

    private async Task<(IPage Page, string Life, string Messages)> OpenLifeAndMessagesAsync(string pageName)
    {
        var page = await browser.NewPageAsync();
        var life = await server.DeployAsync(Samples.Path("life"));
        var messages = await server.DeployAsync(Samples.Path("messages"));
        server.WriteHostPage(pageName, HostPages.TwoFrames(life, messages));
        await page.GotoAsync(new Uri(server.BaseAddress, "test-host/" + pageName).ToString());
        return (page, life, messages);
    }
}
