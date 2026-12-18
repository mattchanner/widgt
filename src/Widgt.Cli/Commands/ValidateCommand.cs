// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using System.Text.Json;

namespace Widgt.Cli.Commands;

/// <summary><c>widgt validate &lt;path&gt;</c>: checks a widget folder or package as the server would.</summary>
internal static class ValidateCommand
{
    public static Command Create()
    {
        var path = new Argument<string>("path") { Description = "A widget folder (with config.xml) or a .wgt file." };
        var json = new Option<bool>("--json") { Description = "Print the result as JSON." };
        var command = new Command("validate", "Check a widget the way the server will when it is deployed.")
        {
            path,
            json,
        };
        command.SetAction(
            async (result, cancellationToken) =>
            {
                var target = result.GetRequiredValue(path);
                var outcome = await WidgetChecker.CheckAsync(target, cancellationToken);
                var output = result.InvocationConfiguration.Output;
                var error = result.InvocationConfiguration.Error;

                if (result.GetValue(json))
                    await output.WriteLineAsync(Json(outcome));
                else
                    await Report.WriteAsync(Report.Label(target), outcome, output, error);

                return outcome.IsValid ? ExitCodes.Success : ExitCodes.Refused;
            }
        );
        return command;
    }

    internal static string Json(ValidationOutcome outcome) =>
        JsonSerializer.Serialize(
            new
            {
                valid = outcome.IsValid,
                id = outcome.Widget?.WidgetId,
                slug = outcome.Widget?.Slug,
                version = outcome.Widget?.Version,
                errors = outcome.Errors,
                warnings = outcome.Warnings,
            },
            JsonSerializerOptions.Web
        );
}
