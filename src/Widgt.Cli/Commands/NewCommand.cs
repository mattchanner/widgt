// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using System.Reflection;
using System.Security;

namespace Widgt.Cli.Commands;

/// <summary><c>widgt new &lt;folder&gt;</c>: writes a small working widget to start from.</summary>
internal static class NewCommand
{
    private const string TemplatePrefix = "Widgt.Cli.Templates.basic.";

    public static Command Create()
    {
        var folder = new Argument<string>("folder")
        {
            Description = "The folder to create. Its name is the widget's name.",
        };
        var id = new Option<string?>("--id")
        {
            Description = "The widget's identifier, an IRI you own. Defaults to https://example.org/widgets/{name}.",
        };
        var force = new Option<bool>("--force") { Description = "Write into a folder that is not empty." };
        var command = new Command("new", "Create a widget folder from a template.") { folder, id, force };
        command.SetAction(
            async (result, cancellationToken) =>
            {
                var target = Path.GetFullPath(result.GetRequiredValue(folder));
                var output = result.InvocationConfiguration.Output;
                var error = result.InvocationConfiguration.Error;

                if (File.Exists(target))
                {
                    await error.WriteLineAsync($"{target} is a file.");
                    return ExitCodes.Refused;
                }
                if (
                    Directory.Exists(target)
                    && Directory.EnumerateFileSystemEntries(target).Any()
                    && !result.GetValue(force)
                )
                {
                    await error.WriteLineAsync($"{target} is not empty. Use --force to write the template into it.");
                    return ExitCodes.Refused;
                }

                var name = Report.Label(target);
                var values = new Dictionary<string, string>
                {
                    ["{{id}}"] = SecurityElement.Escape(
                        result.GetValue(id) ?? $"https://example.org/widgets/{Uri.EscapeDataString(name)}"
                    ),
                    ["{{name}}"] = SecurityElement.Escape(name),
                };

                Directory.CreateDirectory(target);
                var assembly = typeof(NewCommand).Assembly;
                foreach (
                    var resource in assembly
                        .GetManifestResourceNames()
                        .Where(r => r.StartsWith(TemplatePrefix, StringComparison.Ordinal))
                )
                {
                    var text = await ReadAsync(assembly, resource, cancellationToken);
                    foreach (var (placeholder, value) in values)
                        text = text.Replace(placeholder, value, StringComparison.Ordinal);
                    await File.WriteAllTextAsync(
                        Path.Combine(target, resource[TemplatePrefix.Length..]),
                        text,
                        cancellationToken
                    );
                }

                await output.WriteLineAsync($"Created {name} in {target}");
                await output.WriteLineAsync($"  Edit it, then run: widgt deploy \"{target}\"");
                return ExitCodes.Success;
            }
        );
        return command;
    }

    private static async Task<string> ReadAsync(Assembly assembly, string resource, CancellationToken cancellationToken)
    {
        await using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
