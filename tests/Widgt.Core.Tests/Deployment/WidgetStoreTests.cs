// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.Extensions.Options;
using Widgt.Core.Deployment;
using Widgt.Tests;

namespace Widgt.Core.Tests.Deployment;

public sealed class WidgetStoreTests : IDisposable
{
    private readonly string root = TestPackages.TempDirectory();

    public void Dispose() => TestPackages.DeleteDirectory(root);

    [Fact]
    public async Task Archiving_waits_for_a_file_being_read_to_close()
    {
        var store = new WidgetStore(Options.Create(new WidgtOptions { DeployDirectory = root }));
        var live = store.LiveDirectory("e-busy");
        Directory.CreateDirectory(live);
        var page = Path.Combine(live, "index.html");
        await File.WriteAllTextAsync(page, "<p>busy</p>", TestContext.Current.CancellationToken);

        // A request serving the page holds it open; on Windows that refuses the move until it is closed.
        var reading = new FileStream(page, FileMode.Open, FileAccess.Read, FileShare.Read);
        var closed = Task.Delay(300, TestContext.Current.CancellationToken).ContinueWith(_ => reading.Dispose());

        var versionId = store.ArchiveLive("e-busy", DateTimeOffset.UtcNow);
        await closed;

        Assert.False(Directory.Exists(live));
        Assert.True(File.Exists(Path.Combine(store.VersionsDirectory("e-busy"), versionId, "index.html")));
    }
}
