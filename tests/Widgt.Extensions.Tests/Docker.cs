// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics;

namespace Widgt.Extensions.Tests;

/// <summary>Whether Docker can run the Linux containers these tests need. Tests skip when it can't.</summary>
internal static class Docker
{
    private static readonly Lazy<bool> available = new(() =>
    {
        try
        {
            using var process = Process.Start(
                new ProcessStartInfo("docker", "info --format {{.OSType}}")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                }
            )!;
            var output = process.StandardOutput.ReadToEnd();
            return process.WaitForExit(30_000) && process.ExitCode == 0 && output.Trim() == "linux";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    });

    public static bool Available => available.Value;

    public const string Missing = "Docker with Linux containers is not available.";
}
