// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using Microsoft.Playwright;
using Widgt.Tests;
using static Microsoft.Playwright.Assertions;

namespace Widgt.Browser.Tests;

[Collection("browser")]
public class AdminPageTests(LiveServer server, BrowserFixture browser)
{
    private async Task<IPage> OpenAsync(LiveServer? on = null)
    {
        var page = await browser.NewPageAsync();
        await page.GotoAsync((on ?? server).BaseAddress.ToString());
        await Expect(page.Locator("#status")).ToHaveTextAsync("live");
        return page;
    }

    /// <summary>Drops files on the page's drop zone, as dragging them from the desktop would.</summary>
    private static async Task DropAsync(IPage page, params (string Name, byte[] Content)[] files)
    {
        var transfer = await page.EvaluateHandleAsync(
            """
            files => {
              const transfer = new DataTransfer();
              for (const f of files) {
                const bytes = Uint8Array.from(atob(f.content), c => c.charCodeAt(0));
                transfer.items.add(new File([bytes], f.name));
              }
              return transfer;
            }
            """,
            files.Select(f => new { name = f.Name, content = Convert.ToBase64String(f.Content) }).ToArray()
        );
        await page.DispatchEventAsync("#drop-zone", "drop", new { dataTransfer = transfer });
    }

    private static byte[] Bytes(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static ILocator Card(IPage page, string name) =>
        page.Locator(".card")
            .Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true }) });

    [Fact]
    public async Task Dropping_a_package_deploys_it()
    {
        var page = await OpenAsync();

        await DropAsync(page, ("life.wgt", File.ReadAllBytes(Samples.Path("life"))));

        await Expect(Card(page, "Game of Life")).ToBeVisibleAsync();
        await Expect(page.Locator("#feed li").First).ToContainTextAsync("Deployed Game of Life");
    }

    [Fact]
    public async Task Choosing_a_package_deploys_it()
    {
        var page = await OpenAsync();

        await page.Locator("#drop-zone input[type=file]").SetInputFilesAsync(Samples.Path("proverbs"));

        await Expect(page.Locator("#feed li").First).ToContainTextAsync("Deployed");
        await Expect(page.Locator("#results li").First).ToContainTextAsync("proverbs.wgt");
    }

    [Fact]
    public async Task An_invalid_package_lists_its_errors()
    {
        var page = await OpenAsync();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        await using (var entry = await archive.CreateEntry("index.html").OpenAsync())
            await entry.WriteAsync("<p>no manifest</p>"u8.ToArray());

        await DropAsync(page, ("broken.wgt", zip.ToArray()));

        var result = page.Locator("#results li").Filter(new() { HasText = "broken.wgt" });
        await Expect(result).ToContainTextAsync("The widget package is invalid");
        await Expect(result.Locator("ul li").Filter(new() { HasText = "config.xml" })).ToBeVisibleAsync();
        await Expect(result).Not.ToContainTextAsync("{");
    }

    [Fact]
    public async Task Non_packages_are_skipped()
    {
        var page = await OpenAsync();

        await DropAsync(
            page,
            ("notes.txt", "hello"u8.ToArray()),
            ("skipped.wgt", Bytes(TestPackages.Simple("http://e/after-notes")))
        );

        await Expect(page.Locator("#results")).ToContainTextAsync("Not a widget package: notes.txt");
        await Expect(page.Locator("#results li").Filter(new() { HasText = "skipped.wgt" }))
            .ToContainTextAsync("Deployed");
    }

    [Fact]
    public async Task A_missing_key_is_explained()
    {
        await using var locked = await LiveServer.StartLockedAsync();
        var page = await OpenAsync(locked);

        await DropAsync(page, ("life.wgt", File.ReadAllBytes(Samples.Path("life"))));

        await Expect(page.Locator("#key-message")).ToHaveTextAsync("This server needs an API key to change widgets.");
        await Expect(page.Locator("#api-key")).ToBeFocusedAsync();
    }

    private async Task<string> DeployVersionsAsync(string id, params string[] bodies)
    {
        var slug = "";
        for (var i = 0; i < bodies.Length; i++)
        {
            var path = Path.Combine(server.HostPagesDirectory, Guid.NewGuid().ToString("n") + ".wgt");
            await File.WriteAllBytesAsync(
                path,
                Bytes(
                    TestPackages.Create(
                        new Dictionary<string, string>
                        {
                            ["config.xml"] = TestPackages
                                .Manifest(id, version: $"{i + 1}.0")
                                .Replace("<name>Test widget</name>", $"<name>{id}</name>", StringComparison.Ordinal),
                            ["index.html"] = bodies[i],
                        }
                    )
                )
            );
            slug = await server.DeployAsync(path);
        }
        return slug;
    }

    [Fact]
    public async Task Versions_lists_archived_versions()
    {
        await DeployVersionsAsync("http://e/admin-versions", "<p>one</p>", "<p>two</p>");
        var page = await OpenAsync();
        var card = Card(page, "http://e/admin-versions");

        await card.Locator(".versions summary").ClickAsync();

        var rows = card.Locator(".version-list li");
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(rows.First).ToContainTextAsync("Version 1.0, replaced");
        await Expect(rows.First.GetByRole(AriaRole.Button, new() { Name = "Roll back" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Rolling_back_restores_the_old_files()
    {
        await DeployVersionsAsync("http://e/admin-rollback", "<p>old content</p>", "<p>new content</p>");
        var page = await OpenAsync();
        var card = Card(page, "http://e/admin-rollback");
        await Expect(card.FrameLocator(".frame").Locator("p")).ToHaveTextAsync("new content");

        await card.Locator(".versions summary").ClickAsync();
        await card.Locator(".version-list").GetByRole(AriaRole.Button, new() { Name = "Roll back" }).ClickAsync();

        await Expect(page.Locator("#feed li").First).ToContainTextAsync("Rolled back http://e/admin-rollback");
        await Expect(Card(page, "http://e/admin-rollback").FrameLocator(".frame").Locator("p"))
            .ToHaveTextAsync("old content");
    }

    [Fact]
    public async Task Remove_asks_first()
    {
        await DeployVersionsAsync("http://e/admin-remove", "<p>bye</p>");
        var page = await OpenAsync();
        var card = Card(page, "http://e/admin-remove");

        await card.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        var dialog = page.Locator("#remove-dialog");
        await Expect(dialog)
            .ToContainTextAsync(
                "Remove http://e/admin-remove? Its files and every archived version are deleted. This can't be undone."
            );
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep it" }).ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();
        await Expect(card).ToBeVisibleAsync();

        await card.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();

        await Expect(card).ToHaveCountAsync(0);
        await Expect(page.Locator("#feed li").First).ToContainTextAsync("Removed http://e/admin-remove");
    }

    [Fact]
    public async Task Changes_from_elsewhere_appear_live()
    {
        var page = await OpenAsync();

        await DeployVersionsAsync("http://e/admin-elsewhere", "<p>hello</p>");

        await Expect(Card(page, "http://e/admin-elsewhere")).ToBeVisibleAsync();
        await Expect(page.Locator("#feed li").First).ToContainTextAsync("Deployed http://e/admin-elsewhere");
    }

    [Fact]
    public async Task The_key_stays_out_of_the_url_and_the_feed()
    {
        var page = await OpenAsync();
        await page.Locator("#api-key").FillAsync("secret-key-123");

        await DeployVersionsAsync("http://e/admin-key", "<p>k</p>");
        await Expect(page.Locator("#feed li").First).ToContainTextAsync("admin-key");

        Assert.DoesNotContain("secret-key-123", page.Url);
        Assert.DoesNotContain("secret-key-123", await page.Locator("#feed").InnerTextAsync());
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('widgt:apiKey')"));
        Assert.Equal("secret-key-123", await page.EvaluateAsync<string>("sessionStorage.getItem('widgt:apiKey')"));
    }

    [Fact]
    public async Task Other_changes_leave_open_versions_and_running_widgets_alone()
    {
        await DeployVersionsAsync("http://e/admin-steady", "<p>one</p>", "<p>two</p>");
        var page = await OpenAsync();
        var card = Card(page, "http://e/admin-steady");
        await card.Locator(".versions summary").ClickAsync();
        await Expect(card.Locator(".version-list li")).ToHaveCountAsync(1);
        await card.FrameLocator(".frame").Locator("p").EvaluateAsync("p => p.dataset.marked = 'yes'");

        await DeployVersionsAsync("http://e/admin-other", "<p>other</p>");
        await Expect(Card(page, "http://e/admin-other")).ToBeVisibleAsync();

        await Expect(card.Locator(".versions")).ToHaveAttributeAsync("open", "");
        await Expect(card.FrameLocator(".frame").Locator("p[data-marked=yes]")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Focus_stays_on_the_card_after_rolling_back()
    {
        await DeployVersionsAsync("http://e/admin-focus", "<p>one</p>", "<p>two</p>");
        var page = await OpenAsync();
        var card = Card(page, "http://e/admin-focus");
        await card.Locator(".versions summary").ClickAsync();

        await card.Locator(".version-list")
            .GetByRole(AriaRole.Button, new() { Name = "Roll back" })
            .PressAsync("Enter");
        await Expect(page.Locator("#feed li").First).ToContainTextAsync("Rolled back http://e/admin-focus");

        Assert.True(await card.EvaluateAsync<bool>("c => c.contains(document.activeElement)"));
    }

    [Fact]
    public async Task Dropping_anywhere_on_the_page_deploys()
    {
        var page = await OpenAsync();
        var transfer = await page.EvaluateHandleAsync(
            """
            b64 => {
              const t = new DataTransfer();
              t.items.add(new File([Uint8Array.from(atob(b64), c => c.charCodeAt(0))], "anywhere.wgt"));
              return t;
            }
            """,
            Convert.ToBase64String(Bytes(TestPackages.Simple("http://e/admin-anywhere")))
        );

        await page.DispatchEventAsync(
            "#feed",
            "drop",
            new
            {
                dataTransfer = transfer,
                bubbles = true,
                cancelable = true,
            }
        );

        await Expect(page.Locator("#results li").Filter(new() { HasText = "anywhere.wgt" }))
            .ToContainTextAsync("Deployed");
    }
}
