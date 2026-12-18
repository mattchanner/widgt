// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using Widgt.Cli.Watching;

namespace Widgt.Cli.Commands;

/// <summary><c>widgt watch &lt;folder&gt;</c>: deploys a widget folder, then again after every save.</summary>
internal static class WatchCommand
{
    /// <summary>How long the folder must be quiet before a burst of saves is deployed.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    public static Command Create(Func<Uri, HttpClient> httpClients)
    {
        var folder = new Argument<string>("folder") { Description = "The widget folder, with config.xml at its root." };
        var (server, apiKey) = DeployCommand.ServerOptions();
        var command = new Command("watch", "Deploy a widget folder, then deploy it again each time a file changes.")
        {
            folder,
            server,
            apiKey,
        };
        command.SetAction(
            async (result, cancellationToken) =>
            {
                var source = Path.GetFullPath(result.GetRequiredValue(folder));
                var output = result.InvocationConfiguration.Output;
                var error = result.InvocationConfiguration.Error;
                if (!Directory.Exists(source))
                {
                    await error.WriteLineAsync($"{source} is not a folder.");
                    return ExitCodes.Refused;
                }

                var target = await DeployCommand.TargetAsync(result, server, apiKey, httpClients, error);
                if (target is null)
                    return ExitCodes.Refused;

                // Watch before the first deploy, so a save made while it runs is not missed.
                await using var watcher = new DebouncedWatcher(source, Quiet, TimeProvider.System);
                try
                {
                    await DeployOnceAsync(source, target, output, error, cancellationToken);
                    await output.WriteLineAsync($"Watching {source}. Press Ctrl+C to stop.");
                    await foreach (var _ in watcher.ChangesAsync(cancellationToken))
                        await DeployOnceAsync(source, target, output, error, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Ctrl+C: stopping is what was asked for.
                }
                return ExitCodes.Success;
            }
        );
        return command;
    }

    /// <summary>Deploys, and reports anything that goes wrong instead of stopping: the next save may fix it.</summary>
    private static async Task DeployOnceAsync(
        string source,
        DeployTarget target,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await DeployCommand.DeployAsync(source, target, output, error, json: false, cancellationToken);
        }
        // Anything but stopping is reported, even a failure that races Ctrl+C: the loop then stops cleanly.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await error.WriteLineAsync($"{Report.Label(source)}: the deploy failed: {ex.Message}");
        }
    }
}
