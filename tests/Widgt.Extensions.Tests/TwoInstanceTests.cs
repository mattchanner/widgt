// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Widgt.Client;
using Widgt.Contracts;
using Widgt.Tests;

namespace Widgt.Extensions.Tests;

/// <summary>One server instance. Instances made with the same <see cref="Shared"/> settings form one deployment.</summary>
public sealed class ScaleOutServer(IReadOnlyDictionary<string, string?> shared) : WebApplicationFactory<Program>
{
    public const string ApiKey = "test-key";

    public string Root { get; } = TestPackages.TempDirectory();

    public ConcurrentQueue<string> Logs { get; } = new();

    public IReadOnlyDictionary<string, string?> Shared { get; } = shared;

    public WidgtClient CreateWidgtClient() => new(CreateClient(), ApiKey);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.AddProvider(new QueueLogs(Logs)));
        Directory.CreateDirectory(Path.Combine(Root, "features"));
        builder.UseSetting("ConnectionStrings:Widgt", $"Data Source={Path.Combine(Root, "unused.db")}");
        builder.UseSetting("Widgt:DeployDirectory", Path.Combine(Root, "widgets"));
        builder.UseSetting("Widgt:FeatureDirectory", Path.Combine(Root, "features"));
        builder.UseSetting("Widgt:Security:ApiKeys:0", ApiKey);
        builder.UseSetting("Widgt:Security:AllowAnonymousManagement", "false");
        foreach (var (key, value) in Shared)
            builder.UseSetting(key, value);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestPackages.DeleteDirectory(Root);
    }

    private sealed class QueueLogs(ConcurrentQueue<string> logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Logger(logs);

        public void Dispose() { }

        private sealed class Logger(ConcurrentQueue<string> logs) : ILogger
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
            ) => logs.Enqueue($"{logLevel}: {formatter(state, exception)}");
        }
    }
}

public sealed class TwoInstanceTests(AzuriteFixture azurite, RedisFixture redis, PostgreSqlFixture postgres)
    : IClassFixture<AzuriteFixture>,
        IClassFixture<RedisFixture>,
        IClassFixture<PostgreSqlFixture>,
        IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private ScaleOutServer? a;
    private ScaleOutServer? b;

    /// <summary>Two instances sharing a fresh database, container and channel prefix.</summary>
    private (ScaleOutServer A, ScaleOutServer B) Start()
    {
        Docker.Require();
        var unique = "s" + Guid.NewGuid().ToString("n");
        var shared = new Dictionary<string, string?>
        {
            ["ConnectionStrings:WidgtPostgreSql"] = new Npgsql.NpgsqlConnectionStringBuilder(postgres.ConnectionString)
            {
                Database = unique,
            }.ConnectionString,
            ["Widgt:AzureBlobs:ConnectionString"] = azurite.ConnectionString,
            ["Widgt:AzureBlobs:Container"] = unique,
            ["Widgt:Redis:Configuration"] = redis.Configuration,
            ["Widgt:Redis:ChannelPrefix"] = unique,
        };
        a = new ScaleOutServer(shared);
        _ = a.Server; // A migrates the database before B starts.
        b = new ScaleOutServer(shared);
        _ = b.Server;
        return (a, b);
    }

    private static async Task<string> EventuallyServesAsync(ScaleOutServer server, string path, string expected)
    {
        using var client = server.CreateClient();
        var last = "";
        var deadline = DateTime.UtcNow + Patience;
        while (true)
        {
            using var response = await client.GetAsync(path);
            last = $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}";
            if (response.StatusCode == HttpStatusCode.OK && last.Contains(expected, StringComparison.Ordinal))
                return last;
            if (DateTime.UtcNow > deadline)
                Assert.Fail(
                    $"{path} did not serve \"{expected}\" within {Patience}; last: {last}\n{string.Join('\n', server.Logs)}"
                );
            await Task.Delay(100);
        }
    }

    private static MemoryStream Package(string version, string text) =>
        TestPackages.Simple(
            "http://example.org/shared",
            version: version,
            body: $"<!DOCTYPE html><html><head><title>t</title></head><body>{text}</body></html>"
        );

    [Fact]
    public async Task Deploy_on_one_serve_from_the_other()
    {
        var (first, second) = Start();

        var result = await first.CreateWidgtClient().DeployAsync(Package("1.0", "from A"), "w.wgt");

        await EventuallyServesAsync(second, result.Widget.StartFilePath!, "from A");
        var listed = await second.CreateWidgtClient().GetWidgetAsync(result.Widget.Slug);
        Assert.Equal(result.Widget.Revision, listed?.Revision);
    }

    [Fact]
    public async Task Clients_of_the_other_instance_hear_the_deploy()
    {
        var (first, second) = Start();
        var deployed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = WidgtClient.CreateHubConnection(
            second.Server.BaseAddress,
            (_, slug) => deployed.TrySetResult(slug),
            (_, _) => { },
            configure: options =>
            {
                options.WebSocketFactory = (context, token) =>
                    second.Server.CreateWebSocketClient().ConnectAsync(context.Uri, token).AsValueTask();
            }
        );
        await connection.StartAsync();

        var result = await first.CreateWidgtClient().DeployAsync(Package("1.0", "heard"), "w.wgt");

        Assert.Equal(result.Widget.Slug, await deployed.Task.WaitAsync(Patience));
    }

    [Fact]
    public async Task The_other_instance_tells_its_clients_once_it_serves_the_new_files()
    {
        var (first, second) = Start();
        var one = await first.CreateWidgtClient().DeployAsync(Package("1.0", "old files"), "w.wgt");
        await EventuallyServesAsync(second, one.Widget.StartFilePath!, "old files");

        using var reader = second.CreateClient();
        var events = new System.Collections.Concurrent.ConcurrentQueue<Task<string>>();
        await using var connection = WidgtClient.CreateHubConnection(
            second.Server.BaseAddress,
            (_, _) => events.Enqueue(reader.GetStringAsync(one.Widget.StartFilePath)),
            (_, _) => { },
            configure: options =>
            {
                options.WebSocketFactory = (context, token) =>
                    second.Server.CreateWebSocketClient().ConnectAsync(context.Uri, token).AsValueTask();
            }
        );
        await connection.StartAsync();

        await first.CreateWidgtClient().DeployAsync(Package("2.0", "new files"), "w.wgt");

        var deadline = DateTime.UtcNow + Patience;
        while (events.IsEmpty && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        await Task.Delay(1000); // Time for a second, duplicate notice to arrive, if one were sent.
        var page = Assert.Single(events);
        Assert.Contains("new files", await page);
    }

    [Fact]
    public async Task Rollback_on_the_other_instance()
    {
        var (first, second) = Start();
        var one = await first.CreateWidgtClient().DeployAsync(Package("1.0", "version one"), "w.wgt");
        var two = await first.CreateWidgtClient().DeployAsync(Package("2.0", "version two"), "w.wgt");
        await EventuallyServesAsync(second, one.Widget.StartFilePath!, "version two");
        Assert.Equal(one.Widget.Revision, two.ReplacedVersionId);

        var versions = await second.CreateWidgtClient().GetVersionsAsync(one.Widget.Slug);
        var archived = Assert.Single(versions);
        Assert.Equal(one.Widget.Revision, archived.VersionId);
        Assert.Equal("1.0", archived.Version);

        await second.CreateWidgtClient().RollbackAsync(one.Widget.Slug, archived.VersionId);

        await EventuallyServesAsync(first, one.Widget.StartFilePath!, "version one");
        await EventuallyServesAsync(second, one.Widget.StartFilePath!, "version one");
    }

    [Fact]
    public async Task Undeploy_on_one_removes_from_the_other()
    {
        var (first, second) = Start();
        var result = await first.CreateWidgtClient().DeployAsync(Package("1.0", "going"), "w.wgt");
        await EventuallyServesAsync(second, result.Widget.StartFilePath!, "going");

        Assert.True(await first.CreateWidgtClient().UndeployAsync(result.Widget.Slug));

        using var client = second.CreateClient();
        var deadline = DateTime.UtcNow + Patience;
        HttpStatusCode status;
        do
        {
            using var response = await client.GetAsync(result.Widget.StartFilePath);
            status = response.StatusCode;
            if (status == HttpStatusCode.NotFound)
                break;
            await Task.Delay(100);
        } while (DateTime.UtcNow < deadline);
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    public async ValueTask DisposeAsync()
    {
        if (b is not null)
            await b.DisposeAsync();
        if (a is not null)
            await a.DisposeAsync();
    }
}
