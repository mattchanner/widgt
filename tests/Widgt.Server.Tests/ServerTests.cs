// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Widgt.Client;
using Widgt.Contracts;
using Widgt.Tests;

namespace Widgt.Server.Tests;

/// <summary>One server shared by every test in <see cref="ServerTests"/>.</summary>
public sealed class ServerFixture : IDisposable
{
    public WidgtServerFactory Factory { get; } = new();

    public void Dispose() => Factory.Dispose();
}

public class ServerTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private readonly WidgtServerFactory factory = fixture.Factory;

    private async Task<DeploymentResultDto> Deploy(Stream package)
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
        Expect.Equal(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<DeploymentResultDto>())!;
    }

    [Fact]
    public async Task Lists_pubsub_declarations()
    {
        var deployed = await Deploy(
            TestPackages.Simple(
                "http://example.com/declares",
                """
                <feature name="http://widgt.com/pubsub" required="false">
                  <param name="publishes" value="life.state"/>
                  <param name="subscribes" value="life.command host.theme"/>
                </feature>
                """
            )
        );
        var plain = await Deploy(TestPackages.Simple("http://example.com/no-pubsub"));

        using var client = factory.CreateClient();
        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/widgt/" + deployed.Widget.Slug));
        var pubSub = json.RootElement.GetProperty("pubSub");
        Assert.Equal(["life.state"], pubSub.GetProperty("publishes").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(
            ["life.command", "host.theme"],
            pubSub.GetProperty("subscribes").EnumerateArray().Select(e => e.GetString())
        );
        Assert.True(pubSub.GetProperty("restricted").GetBoolean());
        Assert.Equal(["life.state"], deployed.Widget.PubSub?.Publishes);
        Assert.Null(plain.Widget.PubSub);
    }

    private static async Task<JsonElement> Problem(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // ---- Management API security ------------------------------------------------------------

    [Fact]
    public async Task Deploying_without_an_api_key_is_refused()
    {
        using var client = factory.CreateClient(withApiKey: false);
        using var response = await client.PostAsync(
            "/api/widgt",
            WidgtServerFactory.Upload(TestPackages.Simple("http://e/nokey"))
        );
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Deploying_with_a_wrong_api_key_is_refused()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, "wrong");
        using var response = await client.PostAsync(
            "/api/widgt",
            WidgtServerFactory.Upload(TestPackages.Simple("http://e/badkey"))
        );
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Deleting_without_an_api_key_is_refused()
    {
        await Deploy(TestPackages.Simple("http://e/keep"));
        using var client = factory.CreateClient(withApiKey: false);
        using var response = await client.DeleteAsync("/api/widgt/e-keep");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Reading_widgets_needs_no_api_key()
    {
        await Deploy(TestPackages.Simple("http://e/public"));
        using var client = factory.CreateClient(withApiKey: false);
        var widgets = await client.GetFromJsonAsync<WidgetDto[]>("/api/widgt");
        Assert.Contains("e-public", widgets!.Select(w => w.Slug));
    }

    // ---- Deployment through the API ---------------------------------------------------------

    [Fact]
    public async Task Deploy_get_and_delete_round_trip()
    {
        var deployed = await Deploy(TestPackages.Simple("http://example.com/round-trip"));

        Assert.Equal("example-com-round-trip", deployed.Widget.Slug);
        Assert.Equal("Test widget", deployed.Widget.Name);
        Assert.Equal("/widgt/example-com-round-trip/index.html", deployed.Widget.StartFilePath);

        using var client = factory.CreateClient(withApiKey: true);
        var fetched = await client.GetFromJsonAsync<WidgetDto>("/api/widgt/example-com-round-trip");
        Assert.Equal("http://example.com/round-trip", fetched!.Id);

        using (var deleted = await client.DeleteAsync("/api/widgt/example-com-round-trip"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var gone = await client.GetAsync("/api/widgt/example-com-round-trip");
        using var file = await client.GetAsync("/widgt/example-com-round-trip/index.html");
        using var again = await client.DeleteAsync("/api/widgt/example-com-round-trip");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, file.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Deploys_a_raw_package_body()
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var body = new StreamContent(TestPackages.Simple("http://e/raw"));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/widget");

        using var response = await client.PutAsync("/api/widgt", body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/widgt/e-raw", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task An_invalid_package_returns_422_with_every_error()
    {
        using var client = factory.CreateClient(withApiKey: true);
        var package = TestPackages.Simple("not an iri", "<content src=\"missing.html\"/>");
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await Problem(response);
        Assert.True(problem.GetProperty("errors").GetArrayLength() >= 1);
    }

    [Fact]
    public async Task A_file_that_is_not_a_zip_returns_422()
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync(
            "/api/widgt",
            WidgtServerFactory.Upload(new MemoryStream([1, 2, 3, 4]))
        );
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task A_package_over_the_size_limit_returns_413()
    {
        var random = new byte[2 * 1024 * 1024];
        Random.Shared.NextBytes(random);
        var package = TestPackages.CreateBinary(
            [
                new("config.xml", System.Text.Encoding.UTF8.GetBytes(TestPackages.Manifest("http://e/big"))),
                new("blob.bin", random),
            ],
            CompressionLevel.NoCompression
        );

        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task An_unsupported_content_type_returns_415()
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", new StringContent("hello"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Versions_and_rollback_through_the_api()
    {
        await Deploy(TestPackages.Simple("http://e/versioned", version: "1.0", body: "one"));
        var second = await Deploy(TestPackages.Simple("http://e/versioned", version: "2.0", body: "two"));
        Assert.NotNull(second.ReplacedVersionId);

        var widgt = factory.CreateWidgtClient();
        var versions = await widgt.GetVersionsAsync("e-versioned");
        Assert.Equal("1.0", versions.Single().Version);

        var restored = await widgt.RollbackAsync("e-versioned", versions[0].VersionId);
        Assert.Equal("1.0", restored.Version);

        using var client = factory.CreateClient();
        Assert.Equal("one", TestPackages.WithoutRuntime(await client.GetStringAsync("/widgt/e-versioned/index.html")));
    }

    // ---- Serving widget files -----------------------------------------------------------------

    [Fact]
    public async Task Serves_widget_files_exactly_with_hardening_headers()
    {
        // Not the start page: Widgt adds the widget object to start pages, and serves every other file untouched.
        await Deploy(
            TestPackages.Create([
                new("config.xml", TestPackages.Manifest("http://e/served")),
                new("index.html", TestPackages.Html),
                new("other.html", "<p>exact</p>"),
            ])
        );
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/widgt/e-served/other.html");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Regression: the old middleware kept calling the rest of the pipeline after sending a file.
        Assert.Equal("<p>exact</p>", body);
        Assert.Equal(body.Length, response.Content.Headers.ContentLength);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new[] { "nosniff" }, response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Equal(
            new[] { WidgtServerFactory.ContentSecurityPolicy },
            response.Headers.GetValues("Content-Security-Policy")
        );
        Assert.NotNull(response.Headers.ETag);
    }

    [Fact]
    public async Task Answers_conditional_requests_with_304()
    {
        await Deploy(TestPackages.Simple("http://e/etag"));
        using var client = factory.CreateClient();

        using var first = await client.GetAsync("/widgt/e-etag/index.html");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/widgt/e-etag/index.html");
        request.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var second = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Fact]
    public async Task Uses_proper_content_types_for_images_and_svg()
    {
        await Deploy(
            TestPackages.Create(
                new Dictionary<string, string>
                {
                    ["config.xml"] = TestPackages.Manifest("http://e/types"),
                    ["index.html"] = TestPackages.Html,
                    ["icon.svg"] = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>",
                    ["logo.png"] = "not really a png",
                }
            )
        );

        using var client = factory.CreateClient();
        using var svg = await client.GetAsync("/widgt/e-types/icon.svg");
        using var png = await client.GetAsync("/widgt/e-types/logo.png");

        Assert.Equal("image/svg+xml", svg.Content.Headers.ContentType?.MediaType);
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Redirects_the_widget_root_to_its_start_file()
    {
        await Deploy(TestPackages.Simple("http://e/rooted"));
        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        using var response = await client.GetAsync("/widgt/e-rooted/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/widgt/e-rooted/index.html", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Serves_the_localized_copy_for_the_requested_language()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Widgets", "localized.wgt");
        await using (var package = File.OpenRead(path))
        {
            await Deploy(package);
        }

        string Read(string entry)
        {
            using var zip = ZipFile.OpenRead(path);
            using var reader = new StreamReader(zip.GetEntry(entry)!.Open());
            return reader.ReadToEnd();
        }

        using var client = factory.CreateClient();
        async Task<string> Get(string acceptLanguage)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/widgt/locales-testing/index.html");
            request.Headers.Add("Accept-Language", acceptLanguage);
            using var response = await client.SendAsync(request);
            Assert.Contains("Accept-Language", response.Headers.Vary);
            return TestPackages.WithoutRuntime(await response.Content.ReadAsStringAsync());
        }

        Assert.Equal(Read("locales/en-gb/index.html"), await Get("en-GB,en;q=0.8"));
        Assert.Equal(Read("locales/en/index.html"), await Get("fr;q=0.9, en;q=0.5"));
        Assert.Equal(Read("index.html"), await Get("de"));
    }

    [Fact]
    public async Task A_language_in_the_url_wins_over_accept_language_and_falls_back_per_file()
    {
        var package = TestPackages.Create(
            new Dictionary<string, string>
            {
                ["config.xml"] = TestPackages.Manifest("http://e/urllang"),
                ["index.html"] = "root page",
                ["app.js"] = "root script",
                ["locales/fr/index.html"] = "page fr",
                ["locales/en-gb/index.html"] = "page en-gb",
            }
        );
        await Deploy(package);
        using var client = factory.CreateClient();

        async Task<string> Get(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/widgt/e-urllang/{path}");
            request.Headers.Add("Accept-Language", "en-GB");
            using var response = await client.SendAsync(request);
            return response.IsSuccessStatusCode
                ? TestPackages.WithoutRuntime(await response.Content.ReadAsStringAsync())
                : $"{(int)response.StatusCode}";
        }

        Assert.Equal("page en-gb", await Get("index.html")); // no prefix: the browser's language
        Assert.Equal("page fr", await Get("locales/fr/index.html"));
        Assert.Equal("page fr", await Get("locales/fr-CA/index.html")); // fr-ca falls back to fr
        Assert.Equal("root script", await Get("locales/fr/app.js")); // files without a French copy fall back
        Assert.Equal("page en-gb", await Get("locales/de/index.html")); // then Accept-Language applies
        Assert.Equal("404", await Get("locales/fr/missing.js"));
        Assert.NotEqual("top secret", await Get("locales/fr/..%2F..%2F..%2Fsecret.txt"));
    }

    [Fact]
    public async Task The_start_page_redirect_keeps_the_language_in_the_url()
    {
        await Deploy(TestPackages.Simple("http://e/langstart"));
        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        using var response = await client.GetAsync("/widgt/e-langstart/locales/fr/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/widgt/e-langstart/locales/fr/index.html", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("/widgt/e-traversal/..%2F..%2Fsecret.txt")]
    [InlineData("/widgt/e-traversal/%2E%2E/%2E%2E/secret.txt")]
    [InlineData("/widgt/e-traversal/..%5C..%5Csecret.txt")]
    [InlineData("/widgt/..%2Fsecret.txt/x")]
    public async Task Widget_urls_cannot_escape_the_widget(string url)
    {
        await Deploy(TestPackages.Simple("http://e/traversal"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("top secret", body);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Accept_language_cannot_escape_the_widget()
    {
        await Deploy(TestPackages.Simple("http://e/langtraversal"));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/widgt/e-langtraversal/index.html");
        request.Headers.TryAddWithoutValidation("Accept-Language", "../../..");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TestPackages.Html, TestPackages.WithoutRuntime(await response.Content.ReadAsStringAsync()));
    }

    // ---- Features -------------------------------------------------------------------------------

    [Fact]
    public async Task Serves_feature_files_and_injects_them_into_start_files()
    {
        var deployed = await Deploy(
            TestPackages.Simple(
                "http://e/featured",
                "<feature name=\"test-feature\"><param name=\"greeting\" value=\"hi\"/></feature>"
            )
        );
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(deployed.Widget.StartFilePath);
        Assert.Contains("/features?featureId=test-feature&amp;file=lib.js", html);

        using var script = await client.GetAsync("/features?featureId=test-feature&file=lib.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("..\\..\\secret.txt")]
    [InlineData("../../secret.txt")]
    [InlineData("server.smolt")]
    [InlineData("missing.js")]
    public async Task Feature_files_cannot_escape_the_feature_or_leak_server_scripts(string file)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(
            $"/features?featureId=test-feature&file={Uri.EscapeDataString(file)}"
        );
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Feature_files_cannot_be_read_by_absolute_path()
    {
        var secret = Path.Combine(factory.Root, "secret.txt");
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(
            $"/features?featureId=test-feature&file={Uri.EscapeDataString(secret)}"
        );
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Feature_requests_need_both_parameters()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/features?featureId=test-feature");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Server_side_scripts_do_not_run_unless_enabled()
    {
        await Deploy(
            TestPackages.Simple(
                "http://e/noscript",
                "<feature name=\"test-feature\"><param name=\"greeting\" value=\"hi\"/></feature>"
            )
        );
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/e-noscript/api/echo?x=1");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- CORS, notifications and operations -------------------------------------------------------

    [Theory]
    [InlineData(WidgtServerFactory.AllowedOrigin, true)]
    [InlineData("https://evil.example", false)]
    public async Task Cors_only_allows_configured_origins(string origin, bool allowed)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/widgt");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "x-api-key");

        using var response = await client.SendAsync(request);

        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Hub_clients_are_told_about_deployments()
    {
        var deployed = new TaskCompletionSource<(string Id, string Slug)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        await using var connection = WidgtClient.CreateHubConnection(
            factory.Server.BaseAddress,
            (id, slug) => deployed.TrySetResult((id, slug)),
            (_, _) => { },
            configure: options =>
            {
                options.WebSocketFactory = (context, token) =>
                    factory.Server.CreateWebSocketClient().ConnectAsync(context.Uri, token).AsValueTask();
            }
        );
        await connection.StartAsync();

        await Deploy(TestPackages.Simple("http://e/notified"));

        var (widgetId, widgetSlug) = await deployed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("http://e/notified", widgetId);
        Assert.Equal("e-notified", widgetSlug);
    }

    [Fact]
    public async Task Exposes_health_and_openapi()
    {
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/health");
        var openApi = await client.GetStringAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("DeployWidget", openApi);
    }

    [Fact]
    public async Task Widgets_survive_a_restart()
    {
        await Deploy(TestPackages.Simple("http://e/durable"));

        // A second host over the same database and directories, as after a restart.
        using var restarted = factory.WithWebHostBuilder(_ => { });
        using var client = restarted.CreateClient();

        using var response = await client.GetAsync("/widgt/e-durable/index.html");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Revision_survives_a_restart()
    {
        await Deploy(TestPackages.Simple("http://e/revised"));
        var before = await factory.CreateWidgtClient().GetWidgetAsync("e-revised");

        using var restarted = factory.WithWebHostBuilder(_ => { });
        var after = await new Widgt.Client.WidgtClient(restarted.CreateClient()).GetWidgetAsync("e-revised");

        Assert.Matches(@"^\d{8}T\d{9}Z(-\d+)?$", before!.Revision);
        Assert.Equal(before.Revision, after!.Revision);
    }
}

/// <summary>A Smolt-enabled server with a scripted widget deployed, shared by <see cref="SmoltScriptingTests"/>.</summary>
public sealed class SmoltServerFixture : IAsyncLifetime
{
    public WidgtServerFactory Factory { get; } = new(smolt: true);

    public async ValueTask InitializeAsync()
    {
        using var client = Factory.CreateClient(withApiKey: true);
        var package = TestPackages.Simple(
            "http://e/scripted",
            "<feature name=\"test-feature\"><param name=\"greeting\" value=\"hi\"/></feature>"
        );
        using var deploy = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
        Assert.Equal(HttpStatusCode.Created, deploy.StatusCode);
    }

    public ValueTask DisposeAsync()
    {
        Factory.Dispose();
        return ValueTask.CompletedTask;
    }
}

public class SmoltScriptingTests(SmoltServerFixture fixture) : IClassFixture<SmoltServerFixture>
{
    private readonly WidgtServerFactory factory = fixture.Factory;

    [Fact]
    public async Task Runs_a_smolt_middleware_feature()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/widgt/e-scripted/api/echo?x=1", new StringContent("payload"));
        var body = await response.Content.ReadAsStringAsync();

        Expect.Equal(HttpStatusCode.OK, response.StatusCode, body);
        Assert.Equal("method: POST\nquery x: 1\nbody: payload\nparam greeting: hi", body);
        Assert.Contains("[server.smolt] echo", factory.Logs);
    }

    [Fact]
    public async Task The_readme_example_works()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/widgt/e-scripted/api/readme", new StringContent("payload"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"greeting":"hi","body":"payload"}""", await response.Content.ReadAsStringAsync());
        Assert.Contains("[readme.smolt] hello from api/readme", factory.Logs);
    }

    [Theory]
    [InlineData("file", "'File' isn't available")]
    [InlineData("env", "'Env' isn't available")]
    public async Task Scripts_cannot_reach_files_or_the_environment(string attempt, string reason)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync($"/widgt/e-scripted/api/sandbox?try={attempt}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("top secret", body);
        Assert.Contains(factory.Logs, item => item.Contains(reason));
    }

    [Fact]
    public async Task Runaway_scripts_are_stopped()
    {
        using var client = factory.CreateClient();
        var started = System.Diagnostics.Stopwatch.StartNew();
        using var response = await client.GetAsync("/widgt/e-scripted/api/sandbox?try=loop");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(15));
        Assert.Contains(factory.Logs, item => item.Contains("The script took"));
    }

    [Fact]
    public async Task A_script_that_declines_falls_through_to_widget_files()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/e-scripted/api/sandbox?try=pass");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_script_that_does_not_compile_fails_cleanly()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/e-scripted/api/broken");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(factory.Logs, item => item.Contains("broken.smolt failed at 1:"));
    }

    [Fact]
    public async Task The_shipped_echo_feature_runs()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "features");
        Assert.SkipUnless(
            Directory.Exists(Path.Combine(shipped, "echo")),
            "The server's features are not in the test output."
        );

        using var server = factory.WithWebHostBuilder(b => b.UseSetting("Widgt:FeatureDirectory", shipped));
        using (var admin = server.CreateClient())
        {
            admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
            var package = TestPackages.Simple(
                "http://e/echo",
                "<feature name=\"echo\"><param name=\"b\" value=\"2\"/><param name=\"a\" value=\"1\"/></feature>"
            );
            using var deploy = await admin.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
            Assert.Equal(HttpStatusCode.Created, deploy.StatusCode);
        }

        using var client = server.CreateClient();
        using var response = await client.PostAsync("/widgt/e-echo/api/echo", new StringContent("hello"));
        var body = await response.Content.ReadAsStringAsync();

        Expect.Equal(HttpStatusCode.OK, response.StatusCode, string.Join("\n", factory.Logs));
        Assert.Equal("method: POST\npath: api/echo\nbody: hello\nparam a: 1\nparam b: 2", body);
    }

    [Fact]
    public void Every_shipped_feature_script_compiles_cleanly()
    {
        var scripts = Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "features"),
            "*.smolt",
            SearchOption.AllDirectories
        );
        Assert.NotEmpty(scripts);

        foreach (var script in scripts)
        {
            var compiled = Smolt.SmoltLang.Compile(File.ReadAllText(script), script);
            Expect.Equal(
                string.Empty,
                string.Join("; ", compiled.Diagnostics.Select(d => $"{d.Line}:{d.Column} {d.Message}")),
                Path.GetFileName(script)
            );
        }
    }

    [Fact]
    public async Task The_proverbs_sample_widget_gets_proverbs_from_its_feature()
    {
        var package = Path.Combine(Repository.Root(), "samples", "widgets", "proverbs.wgt");
        using var server = factory.WithWebHostBuilder(b =>
            b.UseSetting("Widgt:FeatureDirectory", Path.Combine(AppContext.BaseDirectory, "features"))
        );
        using (var admin = server.CreateClient())
        {
            admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
            await using var stream = File.OpenRead(package);
            using var deploy = await admin.PostAsync("/api/widgt", WidgtServerFactory.Upload(stream));
            Expect.Equal(HttpStatusCode.Created, deploy.StatusCode, await deploy.Content.ReadAsStringAsync());
        }

        using var client = server.CreateClient();
        using var first = await client.GetFromJsonAsync<JsonDocument>("/widgt/example-org-widgt-proverbs/api/proverb");
        var index = first!.RootElement.GetProperty("index").GetInt32();
        Assert.False(string.IsNullOrEmpty(first.RootElement.GetProperty("text").GetString()));

        // A language in the URL (as the dashboard adds) still reaches the feature.
        using var french = await client.GetAsync("/widgt/example-org-widgt-proverbs/locales/fr/api/proverb");
        Assert.Equal(HttpStatusCode.OK, french.StatusCode);

        // ?not= never returns the same proverb twice in a row.
        for (var i = 0; i < 20; i++)
        {
            using var next = await client.GetFromJsonAsync<JsonDocument>(
                $"/widgt/example-org-widgt-proverbs/api/proverb?not={index}"
            );
            Assert.NotEqual(index, next!.RootElement.GetProperty("index").GetInt32());
        }
    }

    [Fact]
    public void Sample_widget_packages_match_their_sources()
    {
        // The .wgt files are committed so the demo needs no build tools; this catches a source edit without a repack
        // (dotnet run samples/widgets/pack.cs).
        var widgets = Path.Combine(Repository.Root(), "samples", "widgets");
        foreach (var source in Directory.GetDirectories(Path.Combine(widgets, "src")))
        {
            var name = Path.GetFileName(source);
            using var package = ZipFile.OpenRead(Path.Combine(widgets, name + ".wgt"));
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var entryName = Path.GetRelativePath(source, file).Replace('\\', '/');
                if (entryName == "build.json")
                    continue;

                var entry = package.GetEntry(entryName);
                Assert.True(entry is not null, $"{name}.wgt has no {entryName}");

                using var stream = entry.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                Assert.True(
                    copy.ToArray().AsSpan().SequenceEqual(File.ReadAllBytes(file)),
                    $"{name}.wgt has an old {entryName}"
                );
            }
        }
    }

    [Fact]
    public async Task Script_source_is_never_served()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/features?featureId=test-feature&file=server.smolt");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
