// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using Widgt.Cli.Commands;

namespace Widgt.Cli;

internal static class Program
{
    public static Task<int> Main(string[] args) => RunAsync(args, Console.Out, Console.Error);

    /// <summary>Runs the tool, printing to the given writers, so tests can run it in-process.</summary>
    internal static Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken = default
    )
    {
        var root = new RootCommand("Create, check, pack and deploy W3C widgets for a Widgt server.")
        {
            ValidateCommand.Create(),
            PackCommand.Create(),
        };
        return root.Parse(args)
            .InvokeAsync(new InvocationConfiguration { Output = output, Error = error }, cancellationToken);
    }
}
