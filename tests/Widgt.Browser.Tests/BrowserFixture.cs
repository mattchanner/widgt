// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Playwright;

namespace Widgt.Browser.Tests;

/// <summary>
/// One headless Chromium shared by the browser tests. When Chromium is not installed the tests are skipped, not failed,
/// so <c>dotnet test</c> works on a fresh clone; on CI (the <c>CI</c> variable is set) they fail instead.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? playwright;
    private IBrowser? browser;
    private string? unavailable;

    public async ValueTask InitializeAsync()
    {
        try
        {
            playwright = await Playwright.CreateAsync();
            browser = await playwright.Chromium.LaunchAsync();
        }
        catch (PlaywrightException ex)
        {
            unavailable = ex.Message;
        }
    }

    /// <summary>Opens a page in a fresh browser context, or skips the test when Chromium is not installed.</summary>
    public async Task<IPage> NewPageAsync(BrowserNewContextOptions? options = null)
    {
        if (browser is null)
        {
            var message =
                "Chromium could not be launched (install it with: pwsh tests/Widgt.Browser.Tests/bin/<config>/net10.0/"
                + $"playwright.ps1 install chromium): {unavailable?.Split('\n')[0]}";

            // CI installs Chromium, so a launch failure there is a broken setup, not a machine without a browser.
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
                Assert.Fail(message);
            Assert.Skip(message);
        }

        var context = await browser.NewContextAsync(options);
        return await context.NewPageAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
            await browser.DisposeAsync();
        playwright?.Dispose();
    }
}

[CollectionDefinition("browser")]
public sealed class BrowserCollection : ICollectionFixture<LiveServer>, ICollectionFixture<BrowserFixture>;
