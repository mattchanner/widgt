// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using Widgt.Core.Packaging;

namespace Widgt.Cli.Commands;

/// <summary><c>widgt pack &lt;folder&gt;</c>: writes a reproducible <c>{folder}.wgt</c>.</summary>
internal static class PackCommand
{
    public static Command Create()
    {
        var folder = new Argument<string>("folder") { Description = "The widget folder, with config.xml at its root." };
        var outputDirectory = new Option<string?>("--output", "-o")
        {
            Description = "Where to write the package. Defaults to the current folder.",
        };
        var command = new Command("pack", "Pack a widget folder into a .wgt, the same bytes every time.")
        {
            folder,
            outputDirectory,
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

                var outcome = await WidgetChecker.CheckAsync(source, cancellationToken);
                if (!outcome.IsValid)
                {
                    await Report.WriteAsync(Report.Label(source), outcome, output, error);
                    return ExitCodes.Refused;
                }

                var directory = Path.GetFullPath(result.GetValue(outputDirectory) ?? Directory.GetCurrentDirectory());
                Directory.CreateDirectory(directory);
                var package = Path.Combine(directory, Report.Label(source) + ".wgt");
                // Written aside, then moved: the package may be going into the folder being packed.
                var temporary = Path.Combine(Path.GetTempPath(), $"widgt-{Guid.NewGuid():N}.wgt");
                try
                {
                    await using (var file = File.Create(temporary))
                        await WidgetPackageWriter.WriteAsync(source, file, cancellationToken);
                    File.Move(temporary, package, overwrite: true);
                }
                finally
                {
                    File.Delete(temporary);
                }

                foreach (var warning in outcome.Warnings)
                    await output.WriteLineAsync($"  warning: {warning}");
                await output.WriteLineAsync(
                    $"{Report.Label(source)}: {package} ({new FileInfo(package).Length:N0} bytes)"
                );
                return ExitCodes.Success;
            }
        );
        return command;
    }
}
