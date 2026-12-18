// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Widgt.Contracts;
using Widgt.Tests;

namespace Widgt.Browser.Tests;

/// <summary>
/// Runs the real server on a real port (TestServer has no socket a browser could reach), against throwaway directories
/// and database, with the server's shipped features, open management, and test host pages served at /test-host/.
/// </summary>
public sealed class LiveServer : IAsyncLifetime
{
    private readonly Factory factory;

    public LiveServer()
    {
        Root = TestPackages.TempDirectory();
        HostPagesDirectory = Path.Combine(Root, "host");
        Directory.CreateDirectory(HostPagesDirectory);
        factory = new Factory(this);
    }

    /// <summary>Gets the server's address, such as http://127.0.0.1:53211/.</summary>
    public Uri BaseAddress { get; private set; } = null!;

    /// <summary>The server's error logs, so a failed request in a test can say why.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Errors { get; } = new();

    /// <summary>Gets the directory served at /test-host/.</summary>
    public string HostPagesDirectory { get; }

    private string Root { get; }

    private bool AnonymousManagement { get; init; } = true;

    /// <summary>A server, not shared with other tests, where changing widgets is refused: no keys, no anonymous access.</summary>
    public static async Task<LiveServer> StartLockedAsync()
    {
        var server = new LiveServer { AnonymousManagement = false };
        await server.InitializeAsync();
        return server;
    }

    public ValueTask InitializeAsync()
    {
        factory.UseKestrel(0);
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        BaseAddress = new Uri(addresses.Addresses.First().TrimEnd('/') + "/");
        return ValueTask.CompletedTask;
    }

    /// <summary>Deploys a widget package and returns its slug.</summary>
    public async Task<string> DeployAsync(string packagePath)
    {
        using var http = new HttpClient { BaseAddress = BaseAddress };
        await using var stream = File.OpenRead(packagePath);
        using var content = new MultipartFormDataContent();
        var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/widget");
        content.Add(file, "widget", Path.GetFileName(packagePath));
        using var response = await http.PutAsync("api/widgt", content);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Deploying {packagePath} failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}"
                    + $"\nServer errors:\n{string.Join("\n", Errors)}"
            );
        var result = await response.Content.ReadFromJsonAsync<DeploymentResultDto>();
        return result!.Widget.Slug;
    }

    /// <summary>Writes a page reachable at <see cref="BaseAddress"/> + "test-host/" + <paramref name="name"/>.</summary>
    public void WriteHostPage(string name, string html) =>
        File.WriteAllText(Path.Combine(HostPagesDirectory, name), html);

    public async ValueTask DisposeAsync()
    {
        await factory.DisposeAsync();
        SqliteConnection.ClearAllPools();
        TestPackages.DeleteDirectory(Root);
    }

    private sealed class Factory(LiveServer server) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:Widgt", $"Data Source={Path.Combine(server.Root, "widgt.db")}");
            builder.UseSetting("Widgt:DeployDirectory", Path.Combine(server.Root, "widgets"));
            builder.UseSetting("Widgt:FeatureDirectory", Path.Combine(AppContext.BaseDirectory, "features"));
            builder.UseSetting("Widgt:SeedDirectory", "");
            builder.UseSetting(
                "Widgt:Security:AllowAnonymousManagement",
                server.AnonymousManagement ? "true" : "false"
            );
            builder.ConfigureLogging(logging => logging.AddProvider(new ErrorCollector(server.Errors)));
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new HostPagesFilter(server.HostPagesDirectory))
            );
        }
    }

    private sealed class ErrorCollector(System.Collections.Concurrent.ConcurrentQueue<string> errors)
        : ILoggerProvider,
            ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (IsEnabled(logLevel))
                errors.Enqueue($"{formatter(state, exception)} {exception}");
        }

        public void Dispose() { }
    }

    private sealed class HostPagesFilter(string directory) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.UseStaticFiles(
                    new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(directory),
                        RequestPath = "/test-host",
                        ServeUnknownFileTypes = false,
                    }
                );
                next(app);
            };
    }
}
