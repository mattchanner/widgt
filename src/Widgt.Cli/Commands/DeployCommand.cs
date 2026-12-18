// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using System.Net;
using System.Text.Json;
using Widgt.Client;
using Widgt.Contracts;
using Widgt.Core.Packaging;

namespace Widgt.Cli.Commands;

/// <summary>Where to deploy, and with which key.</summary>
internal sealed record DeployTarget(Uri Server, string? ApiKey, Func<Uri, HttpClient> HttpClients);

/// <summary><c>widgt deploy &lt;path&gt;</c>: checks a widget folder or package, then deploys it.</summary>
internal static class DeployCommand
{
    public const string ServerVariable = "WIDGT_SERVER";
    public const string ApiKeyVariable = "WIDGT_API_KEY";

    public static Command Create(Func<Uri, HttpClient> httpClients)
    {
        var path = new Argument<string>("path") { Description = "A widget folder (with config.xml) or a .wgt file." };
        var (server, apiKey) = ServerOptions();
        var json = new Option<bool>("--json") { Description = "Print the result as JSON." };
        var command = new Command("deploy", "Check a widget, then deploy it to a Widgt server.")
        {
            path,
            server,
            apiKey,
            json,
        };
        command.SetAction(
            async (result, cancellationToken) =>
            {
                var error = result.InvocationConfiguration.Error;
                var target = await TargetAsync(result, server, apiKey, httpClients, error);
                if (target is null)
                    return ExitCodes.Refused;
                return await DeployAsync(
                    result.GetRequiredValue(path),
                    target,
                    result.InvocationConfiguration.Output,
                    error,
                    result.GetValue(json),
                    cancellationToken
                );
            }
        );
        return command;
    }

    /// <summary>The <c>--server</c> and <c>--api-key</c> options, shared with <c>watch</c>.</summary>
    public static (Option<string?> Server, Option<string?> ApiKey) ServerOptions() =>
        (
            new Option<string?>("--server", "-s")
            {
                Description = $"The Widgt server's address. Defaults to {ServerVariable}.",
            },
            new Option<string?>("--api-key", "-k")
            {
                Description = $"A management API key. Defaults to {ApiKeyVariable}.",
            }
        );

    /// <summary>Reads the server and key from the options or the environment. Null, after saying why, when there is no usable server.</summary>
    public static async Task<DeployTarget?> TargetAsync(
        ParseResult result,
        Option<string?> server,
        Option<string?> apiKey,
        Func<Uri, HttpClient> httpClients,
        TextWriter error
    )
    {
        var address = result.GetValue(server) ?? Environment.GetEnvironmentVariable(ServerVariable);
        if (string.IsNullOrWhiteSpace(address))
        {
            await error.WriteLineAsync($"Set --server or {ServerVariable} to the Widgt server's address.");
            return null;
        }

        if (
            !Uri.TryCreate(address.EndsWith('/') ? address : address + "/", UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            await error.WriteLineAsync($"{address} is not an http or https address.");
            return null;
        }

        var key = result.GetValue(apiKey) ?? Environment.GetEnvironmentVariable(ApiKeyVariable);
        return new DeployTarget(uri, string.IsNullOrEmpty(key) ? null : key, httpClients);
    }

    /// <summary>Checks then deploys a folder or package, printing what happened. Returns the exit code.</summary>
    public static async Task<int> DeployAsync(
        string path,
        DeployTarget target,
        TextWriter output,
        TextWriter error,
        bool json,
        CancellationToken cancellationToken
    )
    {
        var label = Report.Label(path);
        var outcome = await WidgetChecker.CheckAsync(path, cancellationToken);
        if (!outcome.IsValid)
        {
            if (json)
                await output.WriteLineAsync(
                    Json(
                        false,
                        outcome.Widget?.WidgetId,
                        outcome.Widget?.Slug,
                        outcome.Widget?.Version,
                        outcome.Warnings,
                        outcome.Errors
                    )
                );
            else
                await Report.WriteAsync(label, outcome, output, error);
            return ExitCodes.Refused;
        }

        var (exitCode, deployed, problem) = await SendAsync(path, label, target, cancellationToken);
        if (json)
        {
            await output.WriteLineAsync(
                Json(
                    deployed is not null,
                    deployed?.Widget.Id ?? outcome.Widget?.WidgetId,
                    deployed?.Widget.Slug ?? outcome.Widget?.Slug,
                    deployed?.Widget.Version ?? outcome.Widget?.Version,
                    deployed?.Warnings ?? outcome.Warnings,
                    problem is null ? [] : [problem]
                )
            );
            return exitCode;
        }

        if (deployed is null)
        {
            await error.WriteLineAsync(problem);
            return exitCode;
        }
        foreach (var warning in deployed.Warnings)
            await output.WriteLineAsync($"  warning: {warning}");
        await output.WriteLineAsync($"Deployed {label} as {deployed.Widget.Slug}");
        return ExitCodes.Success;
    }

    /// <summary>Uploads the widget. Returns the server's result, or the exit code and the message saying why not.</summary>
    private static async Task<(int ExitCode, DeploymentResultDto? Deployed, string? Problem)> SendAsync(
        string path,
        string label,
        DeployTarget target,
        CancellationToken cancellationToken
    )
    {
        var server = Display(target.Server);
        try
        {
            using var package = new MemoryStream();
            if (Directory.Exists(path))
            {
                await WidgetPackageWriter.WriteAsync(path, package, cancellationToken);
            }
            else
            {
                await using var file = File.OpenRead(path);
                await file.CopyToAsync(package, cancellationToken);
            }
            package.Position = 0;

            using var http = target.HttpClients(target.Server);
            var client = new WidgtClient(
                http,
                target.ApiKey,
                target.Server.AbsolutePath.TrimEnd('/') + WidgtProtocol.DefaultApiPath
            );
            var fileName = label.EndsWith(".wgt", StringComparison.OrdinalIgnoreCase) ? label : label + ".wgt";
            var deployed = await client.DeployAsync(package, fileName, cancellationToken);
            return deployed?.Widget is null
                ? (ExitCodes.Refused, null, NotWidgt(server))
                : (ExitCodes.Success, deployed, null);
        }
        catch (WidgtApiException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return (ExitCodes.Refused, null, $"The server refused the API key. Set --api-key or {ApiKeyVariable}.");
        }
        catch (WidgtApiException ex) when ((int)ex.StatusCode is >= 300 and < 400)
        {
            var location = ex.Location is null ? "another address" : Display(new Uri(target.Server, ex.Location));
            return (
                ExitCodes.Refused,
                null,
                $"{server} redirected to {location}. If that is the Widgt server, use it with --server."
            );
        }
        catch (WidgtApiException ex)
        {
            return (ExitCodes.Refused, null, $"{label}: the server refused it\n  error: {Shorten(ex.Message)}");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return (ExitCodes.Refused, null, NotWidgt(server));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (ExitCodes.Refused, null, $"{label}: {ex.Message}");
        }
        catch (Exception ex)
            when (ex is HttpRequestException
                || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
            )
        {
            return (ExitCodes.Unreachable, null, $"Could not reach {server}: {ex.Message}");
        }
    }

    private static string NotWidgt(string server) =>
        $"{server} did not answer like a Widgt server. Check the address given to --server or {ServerVariable}.";

    /// <summary>An address to print: without any user name or password in it.</summary>
    private static string Display(Uri uri) =>
        uri.UserInfo.Length == 0 ? uri.ToString() : new UriBuilder(uri) { UserName = "", Password = "" }.Uri.ToString();

    /// <summary>The server's message, cut short: a proxy's error page can be long.</summary>
    private static string Shorten(string message) => message.Length <= 500 ? message : message[..500] + "…";

    private static string Json(
        bool deployed,
        string? id,
        string? slug,
        string? version,
        IReadOnlyList<string> warnings,
        IReadOnlyList<string?> errors
    ) =>
        JsonSerializer.Serialize(
            new
            {
                deployed,
                id,
                slug,
                version,
                warnings,
                errors,
            },
            JsonSerializerOptions.Web
        );
}
