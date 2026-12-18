// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Widgt.Client;
using Widgt.Contracts;
using Widgt.Tests;

namespace Widgt.Server.Tests;

/// <summary>Hosts the real server against throwaway directories and a throwaway SQLite database.</summary>
public sealed class WidgtServerFactory : WebApplicationFactory<Program>
{
    public const string ApiKey = "test-key";
    public const string AllowedOrigin = "https://allowed.example";
    public const string ContentSecurityPolicy = "sandbox allow-scripts";

    private readonly bool smolt;
    private readonly long maxPackageBytes;

    public WidgtServerFactory(bool smolt = false, long maxPackageBytes = 1024 * 1024)
    {
        this.smolt = smolt;
        this.maxPackageBytes = maxPackageBytes;

        Root = TestPackages.TempDirectory();
        FeatureDirectory = Path.Combine(Root, "features");

        var feature = Path.Combine(FeatureDirectory, "test-feature");
        Directory.CreateDirectory(feature);
        File.WriteAllText(
            Path.Combine(feature, "feature.xml"),
            """
            <feature>
              <name>test-feature</name>
              <script src="lib.js"/>
              <middleware src="server.smolt" path="api/echo"/>
              <middleware src="sandbox.smolt" path="api/sandbox"/>
              <middleware src="broken.smolt" path="api/broken"/>
              <middleware src="readme.smolt" path="api/readme"/>
            </feature>
            """
        );
        File.WriteAllText(Path.Combine(feature, "lib.js"), "window.testFeature = true;");
        File.WriteAllText(
            Path.Combine(feature, "server.smolt"),
            """
            let SECRET = "server-side-source"

            fun invoke(request, response, params) {
                Log.info("echo")
                response.write("method: " + request.method + "\n")
                response.write("query x: " + request.query["x"] + "\n")
                response.write("body: " + request.body + "\n")
                response.write("param greeting: " + params["greeting"])
                return true
            }
            """
        );

        // Tries what a sandboxed script must not do, chosen by ?try=.
        File.WriteAllText(
            Path.Combine(feature, "sandbox.smolt"),
            """
            fun invoke(request, response, params) {
                let what = request.query["try"]
                if (what == "file") { response.write(File.read("../../secret.txt")) }
                if (what == "env") { response.write(Env.get("PATH")) }
                if (what == "loop") { while (true) { } }
                if (what == "pass") { return false }
                response.write("done")
                return true
            }
            """
        );
        // The example in README.md, kept word for word.
        File.WriteAllText(
            Path.Combine(feature, "readme.smolt"),
            """
            fun invoke(request, response, params) {
                Log.info("hello from ${request.path}")
                response.contentType = "application/json"
                response.write(Json.stringify({ greeting: params["greeting"], body: request.body }))
                return true
            }
            """
        );
        File.WriteAllText(Path.Combine(feature, "broken.smolt"), "fun invoke(request, response, params) {");

        // Files next to (not inside) the feature and deploy directories, which must never be reachable.
        File.WriteAllText(Path.Combine(Root, "secret.txt"), "top secret");
    }

    public string Root { get; }

    /// <summary>Gets every message the server logged, for asserting why something failed.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Logs { get; } = new();

    public string FeatureDirectory { get; }

    public string DeployDirectory => Path.Combine(Root, "widgets");

    public HttpClient CreateClient(bool withApiKey)
    {
        var client = CreateClient();
        if (withApiKey)
            client.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, ApiKey);
        return client;
    }

    public WidgtClient CreateWidgtClient() => new(CreateClient(), ApiKey);

    public static MultipartFormDataContent Upload(Stream package, string fileName = "widget.wgt")
    {
        var content = new MultipartFormDataContent();
        var file = new StreamContent(package);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/widget");
        content.Add(file, "widget", fileName);
        return content;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.AddProvider(new QueueLoggerProvider(Logs)));
        builder.UseSetting("ConnectionStrings:Widgt", $"Data Source={Path.Combine(Root, "widgt.db")}");
        builder.UseSetting("Widgt:DeployDirectory", DeployDirectory);
        builder.UseSetting("Widgt:FeatureDirectory", FeatureDirectory);
        builder.UseSetting(
            "Widgt:Limits:MaxPackageBytes",
            maxPackageBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
        );
        builder.UseSetting("Widgt:Security:ApiKeys:0", ApiKey);
        builder.UseSetting("Widgt:Security:AllowAnonymousManagement", "false");
        builder.UseSetting("Widgt:Security:CorsOrigins:0", AllowedOrigin);
        builder.UseSetting("Widgt:Security:WidgetContentSecurityPolicy", ContentSecurityPolicy);
        builder.UseSetting("Widgt:Scripting:Smolt", smolt ? "true" : "false");
        builder.UseSetting("Widgt:Scripting:SmoltLimits:Timeout", "00:00:02");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        TestPackages.DeleteDirectory(Root);
    }
}

internal sealed class QueueLoggerProvider(System.Collections.Concurrent.ConcurrentQueue<string> logs) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new QueueLogger(logs);

    public void Dispose() { }

    private sealed class QueueLogger(System.Collections.Concurrent.ConcurrentQueue<string> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => logs.Enqueue(formatter(state, exception));
    }
}
