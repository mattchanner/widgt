// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Cli.Tests;

/// <summary>Runs the tool in-process and captures what it prints.</summary>
internal static class Cli
{
    public sealed record Result(int ExitCode, string Output, string Error);

    public static Task<Result> RunAsync(params string[] args) => RunAsync(null, args);

    /// <summary>Runs the tool with its HTTP clients coming from <paramref name="httpClients"/>.</summary>
    public static async Task<Result> RunAsync(Func<Uri, HttpClient>? httpClients, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await Program.RunAsync(args, output, error, TestContext.Current.CancellationToken, httpClients);
        return new Result(exitCode, output.ToString(), error.ToString());
    }
}
