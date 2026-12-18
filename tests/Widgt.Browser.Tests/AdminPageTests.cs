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
}
