// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.CommandLine;
using System.Net;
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
        var command = new Command("deploy", "Check a widget, then deploy it to a Widgt server.")
        {
            path,
            server,
            apiKey,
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
        CancellationToken cancellationToken
    )
    {
        var label = Report.Label(path);
        var outcome = await WidgetChecker.CheckAsync(path, cancellationToken);
        if (!outcome.IsValid)
        {
            await Report.WriteAsync(label, outcome, output, error);
            return ExitCodes.Refused;
        }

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
        try
        {
            var deployed = await client.DeployAsync(
                package,
                label.EndsWith(".wgt") ? label : label + ".wgt",
                cancellationToken
            );
            foreach (var warning in deployed.Warnings)
                await output.WriteLineAsync($"  warning: {warning}");
            await output.WriteLineAsync($"Deployed {label} as {deployed.Widget.Slug}");
            return ExitCodes.Success;
        }
        catch (WidgtApiException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            await error.WriteLineAsync($"The server refused the API key. Set --api-key or {ApiKeyVariable}.");
            return ExitCodes.Refused;
        }
        catch (WidgtApiException ex)
        {
            await error.WriteLineAsync($"{label}: the server refused it");
            await error.WriteLineAsync($"  error: {ex.Message}");
            return ExitCodes.Refused;
        }
        catch (Exception ex)
            when (ex is HttpRequestException
                || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
            )
        {
            await error.WriteLineAsync($"Could not reach {target.Server}: {ex.Message}");
            return ExitCodes.Unreachable;
        }
    }
}
