// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Cli;

/// <summary>Exit codes, as documented: scripts can tell an invalid widget from an unreachable server.</summary>
internal static class ExitCodes
{
    public const int Success = 0;

    /// <summary>The widget is invalid, or the server refused it.</summary>
    public const int Refused = 1;

    /// <summary>The command line was wrong: an unknown command or option, or a missing argument.</summary>
    public const int Usage = 2;

    /// <summary>The server could not be reached.</summary>
    public const int Unreachable = 3;
}

/// <summary>Prints a check's outcome: the verdict and warnings to the output, errors to the error stream.</summary>
internal static class Report
{
    /// <summary>The name to print for a folder or package: its folder or file name.</summary>
    public static string Label(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));

    public static async Task WriteAsync(string label, ValidationOutcome outcome, TextWriter output, TextWriter error)
    {
        if (outcome.IsValid)
        {
            await output.WriteLineAsync($"{label}: valid");
        }
        else
        {
            await error.WriteLineAsync($"{label}: invalid");
            foreach (var problem in outcome.Errors)
                await error.WriteLineAsync($"  error: {problem}");
        }

        foreach (var warning in outcome.Warnings)
            await output.WriteLineAsync($"  warning: {warning}");
    }
}
