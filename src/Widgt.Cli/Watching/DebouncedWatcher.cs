// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Widgt.Cli.Watching;

/// <summary>
/// Watches a folder and its subfolders, and reports each burst of changes once, after the folder has been quiet for
/// the quiet time given. Editors that save by writing a temporary file and renaming it make several events per
/// save; they count as one burst. Paths with a part that starts with a dot (<c>.git</c>, swap files) are ignored.
/// Changes made while the caller is busy with the last burst are kept, and make exactly one more.
/// </summary>
internal sealed class DebouncedWatcher : IAsyncDisposable
{
    private readonly string directory;
    private readonly TimeSpan quiet;
    private readonly TimeProvider clock;
    private readonly FileSystemWatcher watcher;
    private readonly Channel<bool> events = Channel.CreateUnbounded<bool>(new() { SingleReader = true });

    public DebouncedWatcher(string directory, TimeSpan quiet, TimeProvider clock)
    {
        this.directory = Path.GetFullPath(directory);
        this.quiet = quiet;
        this.clock = clock;
        watcher = new FileSystemWatcher(this.directory)
        {
            IncludeSubdirectories = true,
            NotifyFilter =
                NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Changed += OnChanged;
        watcher.Created += OnChanged;
        watcher.Deleted += OnChanged;
        watcher.Renamed += (_, e) =>
        {
            if (!IsHidden(e.OldFullPath) || !IsHidden(e.FullPath))
                events.Writer.TryWrite(true);
        };
        // The watcher lost events (its buffer overflowed): something changed, so treat it as a change.
        watcher.Error += (_, _) => events.Writer.TryWrite(true);
        watcher.EnableRaisingEvents = true;
    }

    /// <summary>Yields once per burst; the value is how many events the burst had.</summary>
    public async IAsyncEnumerable<int> ChangesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var reader = events.Reader;
        while (true)
        {
            if (!await reader.WaitToReadAsync(cancellationToken))
                yield break;
            var count = 0;
            while (true)
            {
                while (reader.TryRead(out _))
                    count++;

                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var more = reader.WaitToReadAsync(wait.Token).AsTask();
                var timer = Task.Delay(quiet, clock, wait.Token);
                var first = await Task.WhenAny(more, timer);
                await wait.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
                if (first == timer || !await more)
                    break;
            }
            yield return count;
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsHidden(e.FullPath))
            events.Writer.TryWrite(true);
    }

    private bool IsHidden(string path) =>
        Path.GetRelativePath(directory, path)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.StartsWith('.') && part is not "." and not "..");

    public ValueTask DisposeAsync()
    {
        watcher.Dispose();
        events.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
