// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Widgt.Contracts;

namespace Widgt.Client;

/// <summary>Thrown when the Widgt server rejects a request.</summary>
public sealed class WidgtApiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>Where the server pointed, when it answered with a redirect.</summary>
    public Uri? Location { get; init; }
}

/// <summary>
/// A client for the Widgt REST API. Give it an <see cref="HttpClient"/> whose <see cref="HttpClient.BaseAddress"/>
/// is the server root, for example from <c>IHttpClientFactory</c>.
/// </summary>
public sealed class WidgtClient(HttpClient http, string? apiKey = null, string apiPath = WidgtProtocol.DefaultApiPath)
{
    private readonly string api = apiPath.TrimEnd('/');

    /// <summary>Lists the deployed widgets.</summary>
    public async Task<IReadOnlyList<WidgetDto>> GetWidgetsAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<WidgetDto[]>(api, cancellationToken) ?? [];

    /// <summary>Gets one widget, or null when it is not deployed.</summary>
    public async Task<WidgetDto?> GetWidgetAsync(string slug, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"{api}/{Uri.EscapeDataString(slug)}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<WidgetDto>(cancellationToken);
    }

    /// <summary>Deploys a widget package.</summary>
    public async Task<DeploymentResultDto> DeployAsync(
        Stream package,
        string fileName,
        CancellationToken cancellationToken = default
    )
    {
        using var content = new MultipartFormDataContent();
        var file = new StreamContent(package);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/widget");
        content.Add(file, "widget", fileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, api) { Content = content };
        using var response = await SendAsync(request, cancellationToken);
        return (await response.Content.ReadFromJsonAsync<DeploymentResultDto>(cancellationToken))!;
    }

    /// <summary>Removes a widget. Returns false when it was not deployed.</summary>
    public async Task<bool> UndeployAsync(string slug, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{api}/{Uri.EscapeDataString(slug)}");
        using var response = await SendAsync(request, cancellationToken, allowNotFound: true);
        return response.StatusCode != HttpStatusCode.NotFound;
    }

    /// <summary>Lists the archived versions of a widget.</summary>
    public async Task<IReadOnlyList<WidgetVersionDto>> GetVersionsAsync(
        string slug,
        CancellationToken cancellationToken = default
    ) =>
        await http.GetFromJsonAsync<WidgetVersionDto[]>(
            $"{api}/{Uri.EscapeDataString(slug)}/versions",
            cancellationToken
        ) ?? [];

    /// <summary>Rolls a widget back to an archived version (the newest when <paramref name="versionId"/> is null).</summary>
    public async Task<WidgetDto> RollbackAsync(
        string slug,
        string? versionId = null,
        CancellationToken cancellationToken = default
    )
    {
        var uri = $"{api}/{Uri.EscapeDataString(slug)}/rollback";
        if (versionId is not null)
            uri += $"?versionId={Uri.EscapeDataString(versionId)}";

        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        using var response = await SendAsync(request, cancellationToken);
        return (await response.Content.ReadFromJsonAsync<WidgetDto>(cancellationToken))!;
    }

    /// <summary>
    /// Creates (but does not start) a hub connection that receives deployment notifications. It connects over
    /// WebSockets without SignalR's negotiate request, so it works behind a load balancer without sticky sessions;
    /// <paramref name="configure"/> runs after these settings and can change them.
    /// </summary>
    /// <param name="serverRoot">The server root, for example <c>http://localhost:5000</c>.</param>
    /// <param name="deployed">Called with the widget id and slug when a widget is deployed.</param>
    /// <param name="undeployed">Called with the widget id and slug when a widget is removed.</param>
    /// <param name="hubPath">The hub path.</param>
    /// <param name="configure">Optional connection settings, for example a custom message handler.</param>
    public static HubConnection CreateHubConnection(
        Uri serverRoot,
        Action<string, string> deployed,
        Action<string, string> undeployed,
        string hubPath = WidgtProtocol.DefaultHubPath,
        Action<Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions>? configure = null
    )
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(serverRoot, hubPath), options =>
            {
                // WebSockets straight away: negotiating first needs sticky sessions behind a load balancer.
                options.SkipNegotiation = true;
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                configure?.Invoke(options);
            })
            .WithAutomaticReconnect()
            .Build();

        connection.On(WidgtProtocol.WidgetDeployed, deployed);
        connection.On(WidgtProtocol.WidgetUndeployed, undeployed);
        return connection;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        bool allowNotFound = false
    )
    {
        if (!string.IsNullOrEmpty(apiKey))
            request.Headers.Add(WidgtProtocol.ApiKeyHeader, apiKey);

        var response = await http.SendAsync(request, cancellationToken);
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            return response;

        await EnsureSuccessAsync(response, cancellationToken);
        return response;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var detail = await response.Content.ReadAsStringAsync(cancellationToken);
        response.Dispose();
        throw new WidgtApiException(response.StatusCode, $"Widgt returned {(int)response.StatusCode}: {detail}")
        {
            Location = response.Headers.Location,
        };
    }
}
