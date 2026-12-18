// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using Widgt.Cli.Commands;

namespace Widgt.Cli;

internal static class Program
{
    public static Task<int> Main(string[] args) => RunAsync(args, Console.Out, Console.Error);

    /// <summary>Runs the tool, printing to the given writers, so tests can run it in-process.</summary>
    internal static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken = default,
        Func<Uri, HttpClient>? httpClients = null
    )
    {
        // Redirects are reported, not followed: following one would send the API key wherever it points.
        httpClients ??= server => new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            BaseAddress = server,
        };
        var root = new RootCommand("Create, check, pack and deploy W3C widgets for a Widgt server.")
        {
            ValidateCommand.Create(),
            PackCommand.Create(),
            NewCommand.Create(),
            DeployCommand.Create(httpClients),
            WatchCommand.Create(httpClients),
        };
        var parsed = root.Parse(args);
        var exitCode = await parsed.InvokeAsync(
            new InvocationConfiguration { Output = output, Error = error },
            cancellationToken
        );
        // System.CommandLine prints the problem and the help, then returns 1, the code for an invalid widget.
        return parsed.Errors.Count > 0 ? ExitCodes.Usage : exitCode;
    }
}
