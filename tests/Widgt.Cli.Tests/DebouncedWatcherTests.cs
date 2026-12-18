// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Widgt.Cli.Watching;
using Widgt.Tests;

namespace Widgt.Cli.Tests;

public sealed class DebouncedWatcherTests : IAsyncDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    private readonly string root = TestPackages.TempDirectory();
    private readonly FakeTimeProvider clock = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<int> bursts = Channel.CreateUnbounded<int>();
    private readonly DebouncedWatcher watcher;
    private readonly Task reading;

    public DebouncedWatcherTests()
    {
        watcher = new DebouncedWatcher(root, Quiet, clock);
        reading = Task.Run(async () =>
        {
            await foreach (var count in watcher.ChangesAsync(stop.Token))
                await bursts.Writer.WriteAsync(count);
        });
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(5)));
        await watcher.DisposeAsync();
        stop.Dispose();
        TestPackages.DeleteDirectory(root);
    }

    /// <summary>Lets the file system's events reach the watcher, so the clock moves after they are seen.</summary>
    private static Task SettleAsync() => Task.Delay(250);

    private async Task<int?> NextBurstAsync(TimeSpan wait)
    {
        using var timeout = new CancellationTokenSource(wait);
        try
        {
            return await bursts.Reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    [Fact]
    public async Task One_burst_yields_once()
    {
        for (var i = 0; i < 5; i++)
            await File.WriteAllTextAsync(Path.Combine(root, $"file{i}.txt"), "x");
        await SettleAsync();

        clock.Advance(Quiet);

        Assert.True(await NextBurstAsync(TimeSpan.FromSeconds(5)) >= 5);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(await NextBurstAsync(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task Nothing_yields_until_it_has_been_quiet()
    {
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "x");
        await SettleAsync();

        clock.Advance(Quiet - TimeSpan.FromMilliseconds(1));

        Assert.Null(await NextBurstAsync(TimeSpan.FromMilliseconds(300)));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.NotNull(await NextBurstAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Separate_bursts_yield_twice()
    {
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "x");
        await SettleAsync();
        clock.Advance(Quiet);
        Assert.NotNull(await NextBurstAsync(TimeSpan.FromSeconds(5)));

        await File.WriteAllTextAsync(Path.Combine(root, "b.txt"), "x");
        await SettleAsync();
        clock.Advance(Quiet);
        Assert.NotNull(await NextBurstAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Hidden_paths_are_ignored()
    {
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        await SettleAsync();
        clock.Advance(Quiet);
        await NextBurstAsync(TimeSpan.FromMilliseconds(300));

        await File.WriteAllTextAsync(Path.Combine(root, ".git", "index"), "x");
        await File.WriteAllTextAsync(Path.Combine(root, ".swap"), "x");
        await SettleAsync();
        clock.Advance(Quiet);

        Assert.Null(await NextBurstAsync(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task A_save_by_rename_counts_as_one_burst()
    {
        // How VS Code and JetBrains save: write a temporary file, then rename it over the original.
        var target = Path.Combine(root, "index.html");
        await File.WriteAllTextAsync(target, "old");
        await SettleAsync();
        clock.Advance(Quiet);
        await NextBurstAsync(TimeSpan.FromSeconds(5));

        var temporary = Path.Combine(root, "index.html.tmp");
        await File.WriteAllTextAsync(temporary, "new");
        File.Move(temporary, target, overwrite: true);
        await SettleAsync();
        clock.Advance(Quiet);

        Assert.NotNull(await NextBurstAsync(TimeSpan.FromSeconds(5)));
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(await NextBurstAsync(TimeSpan.FromMilliseconds(300)));
    }
}
