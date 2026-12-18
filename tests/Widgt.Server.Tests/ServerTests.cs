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

[TestFixture]
public class ServerTests
{
    private WidgtServerFactory factory = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp() => factory = new WidgtServerFactory();

    [OneTimeTearDown]
    public void OneTimeTearDown() => factory.Dispose();

    private async Task<DeploymentResultDto> Deploy(Stream package)
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<DeploymentResultDto>())!;
    }

    private static async Task<JsonElement> Problem(HttpResponseMessage response)
    {
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // ---- Management API security ------------------------------------------------------------

    [Test]
    public async Task Deploying_without_an_api_key_is_refused()
    {
        using var client = factory.CreateClient(withApiKey: false);
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(TestPackages.Simple("http://e/nokey")));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Deploying_with_a_wrong_api_key_is_refused()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, "wrong");
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(TestPackages.Simple("http://e/badkey")));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Deleting_without_an_api_key_is_refused()
    {
        await Deploy(TestPackages.Simple("http://e/keep"));
        using var client = factory.CreateClient(withApiKey: false);
        using var response = await client.DeleteAsync("/api/widgt/e-keep");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Reading_widgets_needs_no_api_key()
    {
        await Deploy(TestPackages.Simple("http://e/public"));
        using var client = factory.CreateClient(withApiKey: false);
        var widgets = await client.GetFromJsonAsync<WidgetDto[]>("/api/widgt");
        Assert.That(widgets!.Select(w => w.Slug), Does.Contain("e-public"));
    }

    // ---- Deployment through the API ---------------------------------------------------------

    [Test]
    public async Task Deploy_get_and_delete_round_trip()
    {
        var deployed = await Deploy(TestPackages.Simple("http://example.com/round-trip"));

        Assert.Multiple(() =>
        {
            Assert.That(deployed.Widget.Slug, Is.EqualTo("example-com-round-trip"));
            Assert.That(deployed.Widget.Name, Is.EqualTo("Test widget"));
            Assert.That(deployed.Widget.StartFilePath, Is.EqualTo("/widgt/example-com-round-trip/index.html"));
        });

        using var client = factory.CreateClient(withApiKey: true);
        var fetched = await client.GetFromJsonAsync<WidgetDto>("/api/widgt/example-com-round-trip");
        Assert.That(fetched!.Id, Is.EqualTo("http://example.com/round-trip"));

        using (var deleted = await client.DeleteAsync("/api/widgt/example-com-round-trip"))
        {
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }

        using var gone = await client.GetAsync("/api/widgt/example-com-round-trip");
        using var file = await client.GetAsync("/widgt/example-com-round-trip/index.html");
        using var again = await client.DeleteAsync("/api/widgt/example-com-round-trip");
        Assert.Multiple(() =>
        {
            Assert.That(gone.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(file.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task Deploys_a_raw_package_body()
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var body = new StreamContent(TestPackages.Simple("http://e/raw"));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/widget");

        using var response = await client.PutAsync("/api/widgt", body);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(response.Headers.Location?.ToString(), Is.EqualTo("/api/widgt/e-raw"));
    }

    [Test]
    public async Task An_invalid_package_returns_422_with_every_error()
    {
        using var client = factory.CreateClient(withApiKey: true);
        var package = TestPackages.Simple("not an iri", "<content src=\"missing.html\"/>");
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
        var problem = await Problem(response);
        Assert.That(problem.GetProperty("errors").GetArrayLength(), Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public async Task A_file_that_is_not_a_zip_returns_422()
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(new MemoryStream([1, 2, 3, 4])));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
    }

    [Test]
    public async Task A_package_over_the_size_limit_returns_413()
    {
        var random = new byte[2 * 1024 * 1024];
        Random.Shared.NextBytes(random);
        var package = TestPackages.CreateBinary(
            [new("config.xml", System.Text.Encoding.UTF8.GetBytes(TestPackages.Manifest("http://e/big"))), new("blob.bin", random)],
            CompressionLevel.NoCompression);

        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
    }

    [Test]
    public async Task An_unsupported_content_type_returns_415()
    {
        using var client = factory.CreateClient(withApiKey: true);
        using var response = await client.PostAsync("/api/widgt", new StringContent("hello"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType));
    }

    [Test]
    public async Task Versions_and_rollback_through_the_api()
    {
        await Deploy(TestPackages.Simple("http://e/versioned", version: "1.0", body: "one"));
        var second = await Deploy(TestPackages.Simple("http://e/versioned", version: "2.0", body: "two"));
        Assert.That(second.ReplacedVersionId, Is.Not.Null);

        var widgt = factory.CreateWidgtClient();
        var versions = await widgt.GetVersionsAsync("e-versioned");
        Assert.That(versions.Single().Version, Is.EqualTo("1.0"));

        var restored = await widgt.RollbackAsync("e-versioned", versions[0].VersionId);
        Assert.That(restored.Version, Is.EqualTo("1.0"));

        using var client = factory.CreateClient();
        Assert.That(await client.GetStringAsync("/widgt/e-versioned/index.html"), Is.EqualTo("one"));
    }

    // ---- Serving widget files -----------------------------------------------------------------

    [Test]
    public async Task Serves_widget_files_exactly_with_hardening_headers()
    {
        await Deploy(TestPackages.Simple("http://e/served", body: "<p>exact</p>"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/widgt/e-served/index.html");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            // Regression: the old middleware kept calling the rest of the pipeline after sending a file.
            Assert.That(body, Is.EqualTo("<p>exact</p>"));
            Assert.That(response.Content.Headers.ContentLength, Is.EqualTo(body.Length));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
            Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
            Assert.That(response.Headers.GetValues("Content-Security-Policy"), Is.EqualTo(new[] { WidgtServerFactory.ContentSecurityPolicy }));
            Assert.That(response.Headers.ETag, Is.Not.Null);
        });
    }

    [Test]
    public async Task Answers_conditional_requests_with_304()
    {
        await Deploy(TestPackages.Simple("http://e/etag"));
        using var client = factory.CreateClient();

        using var first = await client.GetAsync("/widgt/e-etag/index.html");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/widgt/e-etag/index.html");
        request.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var second = await client.SendAsync(request);

        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
    }

    [Test]
    public async Task Uses_proper_content_types_for_images_and_svg()
    {
        await Deploy(TestPackages.Create(new Dictionary<string, string>
        {
            ["config.xml"] = TestPackages.Manifest("http://e/types"),
            ["index.html"] = TestPackages.Html,
            ["icon.svg"] = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>",
            ["logo.png"] = "not really a png",
        }));

        using var client = factory.CreateClient();
        using var svg = await client.GetAsync("/widgt/e-types/icon.svg");
        using var png = await client.GetAsync("/widgt/e-types/logo.png");

        Assert.That(svg.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/svg+xml"));
        Assert.That(png.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
    }

    [Test]
    public async Task Redirects_the_widget_root_to_its_start_file()
    {
        await Deploy(TestPackages.Simple("http://e/rooted"));
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/widgt/e-rooted/");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.ToString(), Is.EqualTo("/widgt/e-rooted/index.html"));
    }

    [Test]
    public async Task Serves_the_localized_copy_for_the_requested_language()
    {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Widgets", "localized.wgt");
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
            Assert.That(response.Headers.Vary, Does.Contain("Accept-Language"));
            return await response.Content.ReadAsStringAsync();
        }

        Assert.Multiple(async () =>
        {
            Assert.That(await Get("en-GB,en;q=0.8"), Is.EqualTo(Read("locales/en-gb/index.html")));
            Assert.That(await Get("fr;q=0.9, en;q=0.5"), Is.EqualTo(Read("locales/en/index.html")));
            Assert.That(await Get("de"), Is.EqualTo(Read("index.html")));
        });
    }

    [Test]
    public async Task A_language_in_the_url_wins_over_accept_language_and_falls_back_per_file()
    {
        var package = TestPackages.Create(new Dictionary<string, string>
        {
            ["config.xml"] = TestPackages.Manifest("http://e/urllang"),
            ["index.html"] = "root page",
            ["app.js"] = "root script",
            ["locales/fr/index.html"] = "page fr",
            ["locales/en-gb/index.html"] = "page en-gb",
        });
        await Deploy(package);
        using var client = factory.CreateClient();

        async Task<string> Get(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/widgt/e-urllang/{path}");
            request.Headers.Add("Accept-Language", "en-GB");
            using var response = await client.SendAsync(request);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : $"{(int)response.StatusCode}";
        }

        Assert.Multiple(async () =>
        {
            Assert.That(await Get("index.html"), Is.EqualTo("page en-gb"), "no prefix: the browser's language");
            Assert.That(await Get("locales/fr/index.html"), Is.EqualTo("page fr"));
            Assert.That(await Get("locales/fr-CA/index.html"), Is.EqualTo("page fr"), "fr-ca falls back to fr");
            Assert.That(await Get("locales/fr/app.js"), Is.EqualTo("root script"), "files without a French copy fall back");
            Assert.That(await Get("locales/de/index.html"), Is.EqualTo("page en-gb"), "then Accept-Language applies");
            Assert.That(await Get("locales/fr/missing.js"), Is.EqualTo("404"));
            Assert.That(await Get("locales/fr/..%2F..%2F..%2Fsecret.txt"), Is.Not.EqualTo("top secret"));
        });
    }

    [Test]
    public async Task The_start_page_redirect_keeps_the_language_in_the_url()
    {
        await Deploy(TestPackages.Simple("http://e/langstart"));
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/widgt/e-langstart/locales/fr/");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.ToString(), Is.EqualTo("/widgt/e-langstart/locales/fr/index.html"));
    }

    [TestCase("/widgt/e-traversal/..%2F..%2Fsecret.txt")]
    [TestCase("/widgt/e-traversal/%2E%2E/%2E%2E/secret.txt")]
    [TestCase("/widgt/e-traversal/..%5C..%5Csecret.txt")]
    [TestCase("/widgt/..%2Fsecret.txt/x")]
    public async Task Widget_urls_cannot_escape_the_widget(string url)
    {
        await Deploy(TestPackages.Simple("http://e/traversal"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(body, Does.Not.Contain("top secret"));
        Assert.That(response.StatusCode, Is.Not.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Accept_language_cannot_escape_the_widget()
    {
        await Deploy(TestPackages.Simple("http://e/langtraversal"));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/widgt/e-langtraversal/index.html");
        request.Headers.TryAddWithoutValidation("Accept-Language", "../../..");

        using var response = await client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(TestPackages.Html));
    }

    // ---- Features -------------------------------------------------------------------------------

    [Test]
    public async Task Serves_feature_files_and_injects_them_into_start_files()
    {
        var deployed = await Deploy(TestPackages.Simple("http://e/featured", "<feature name=\"test-feature\"><param name=\"greeting\" value=\"hi\"/></feature>"));
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(deployed.Widget.StartFilePath);
        Assert.That(html, Does.Contain("/features?featureId=test-feature&amp;file=lib.js"));

        using var script = await client.GetAsync("/features?featureId=test-feature&file=lib.js");
        Assert.That(script.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(script.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/javascript"));
    }

    [TestCase("../secret.txt")]
    [TestCase("..\\..\\secret.txt")]
    [TestCase("../../secret.txt")]
    [TestCase("server.smolt")]
    [TestCase("missing.js")]
    public async Task Feature_files_cannot_escape_the_feature_or_leak_server_scripts(string file)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync($"/features?featureId=test-feature&file={Uri.EscapeDataString(file)}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Feature_files_cannot_be_read_by_absolute_path()
    {
        var secret = Path.Combine(factory.Root, "secret.txt");
        using var client = factory.CreateClient();
        using var response = await client.GetAsync($"/features?featureId=test-feature&file={Uri.EscapeDataString(secret)}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Feature_requests_need_both_parameters()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/features?featureId=test-feature");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Server_side_scripts_do_not_run_unless_enabled()
    {
        await Deploy(TestPackages.Simple("http://e/noscript", "<feature name=\"test-feature\"><param name=\"greeting\" value=\"hi\"/></feature>"));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/e-noscript/api/echo?x=1");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ---- CORS, notifications and operations -------------------------------------------------------

    [TestCase(WidgtServerFactory.AllowedOrigin, true)]
    [TestCase("https://evil.example", false)]
    public async Task Cors_only_allows_configured_origins(string origin, bool allowed)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/widgt");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "x-api-key");

        using var response = await client.SendAsync(request);

        Assert.That(response.Headers.Contains("Access-Control-Allow-Origin"), Is.EqualTo(allowed));
    }

    [Test]
    public async Task Hub_clients_are_told_about_deployments()
    {
        var deployed = new TaskCompletionSource<(string Id, string Slug)>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = WidgtClient.CreateHubConnection(
            factory.Server.BaseAddress,
            (id, slug) => deployed.TrySetResult((id, slug)),
            (_, _) => { },
            configure: options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            });
        await connection.StartAsync();

        await Deploy(TestPackages.Simple("http://e/notified"));

        var (widgetId, widgetSlug) = await deployed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That(widgetId, Is.EqualTo("http://e/notified"));
        Assert.That(widgetSlug, Is.EqualTo("e-notified"));
    }

    [Test]
    public async Task Exposes_health_and_openapi()
    {
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/health");
        var openApi = await client.GetStringAsync("/openapi/v1.json");

        Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(openApi, Does.Contain("DeployWidget"));
    }

    [Test]
    public async Task Widgets_survive_a_restart()
    {
        await Deploy(TestPackages.Simple("http://e/durable"));

        // A second host over the same database and directories, as after a restart.
        using var restarted = factory.WithWebHostBuilder(_ => { });
        using var client = restarted.CreateClient();

        using var response = await client.GetAsync("/widgt/e-durable/index.html");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}

[TestFixture]
public class SmoltScriptingTests
{
    private WidgtServerFactory factory = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        factory = new WidgtServerFactory(smolt: true);
        using var client = factory.CreateClient(withApiKey: true);
        var package = TestPackages.Simple("http://e/scripted", "<feature name=\"test-feature\"><param name=\"greeting\" value=\"hi\"/></feature>");
        using var deploy = await client.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
        Assert.That(deploy.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [OneTimeTearDown]
    public void OneTimeTearDown() => factory.Dispose();

    [Test]
    public async Task Runs_a_smolt_middleware_feature()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/widgt/e-scripted/api/echo?x=1", new StringContent("payload"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        Assert.That(body, Is.EqualTo("method: POST\nquery x: 1\nbody: payload\nparam greeting: hi"));
        Assert.That(factory.Logs, Has.Some.EqualTo("[server.smolt] echo"));
    }

    [Test]
    public async Task The_readme_example_works()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/widgt/e-scripted/api/readme", new StringContent("payload"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("""{"greeting":"hi","body":"payload"}"""));
        Assert.That(factory.Logs, Has.Some.EqualTo("[readme.smolt] hello from api/readme"));
    }

    [TestCase("file", "'File' isn't available")]
    [TestCase("env", "'Env' isn't available")]
    public async Task Scripts_cannot_reach_files_or_the_environment(string attempt, string reason)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync($"/widgt/e-scripted/api/sandbox?try={attempt}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
        Assert.That(body, Does.Not.Contain("top secret"));
        Assert.That(factory.Logs, Has.Some.Contains(reason));
    }

    [Test]
    public async Task Runaway_scripts_are_stopped()
    {
        using var client = factory.CreateClient();
        var started = System.Diagnostics.Stopwatch.StartNew();
        using var response = await client.GetAsync("/widgt/e-scripted/api/sandbox?try=loop");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
        Assert.That(started.Elapsed, Is.LessThan(TimeSpan.FromSeconds(15)));
        Assert.That(factory.Logs, Has.Some.Contains("The script took"));
    }

    [Test]
    public async Task A_script_that_declines_falls_through_to_widget_files()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/e-scripted/api/sandbox?try=pass");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task A_script_that_does_not_compile_fails_cleanly()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/e-scripted/api/broken");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
        Assert.That(factory.Logs, Has.Some.Contains("broken.smolt failed at 1:"));
    }

    [Test]
    public async Task The_shipped_echo_feature_runs()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "features");
        Assume.That(Directory.Exists(Path.Combine(shipped, "echo")), "The server's features are copied to the test output.");

        using var server = factory.WithWebHostBuilder(b => b.UseSetting("Widgt:FeatureDirectory", shipped));
        using (var admin = server.CreateClient())
        {
            admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
            var package = TestPackages.Simple("http://e/echo", "<feature name=\"echo\"><param name=\"b\" value=\"2\"/><param name=\"a\" value=\"1\"/></feature>");
            using var deploy = await admin.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
            Assert.That(deploy.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        using var client = server.CreateClient();
        using var response = await client.PostAsync("/widgt/e-echo/api/echo", new StringContent("hello"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), string.Join("\n", factory.Logs));
        Assert.That(body, Is.EqualTo("method: POST\npath: api/echo\nbody: hello\nparam a: 1\nparam b: 2"));
    }

    [Test]
    public void Every_shipped_feature_script_compiles_cleanly()
    {
        var scripts = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "features"), "*.smolt", SearchOption.AllDirectories);
        Assert.That(scripts, Is.Not.Empty);

        Assert.Multiple(() =>
        {
            foreach (var script in scripts)
            {
                var compiled = Smolt.SmoltLang.Compile(File.ReadAllText(script), script);
                Assert.That(compiled.Diagnostics.Select(d => $"{d.Line}:{d.Column} {d.Message}"), Is.Empty, Path.GetFileName(script));
            }
        });
    }

    [Test]
    public async Task The_proverbs_sample_widget_gets_proverbs_from_its_feature()
    {
        var package = Path.Combine(RepositoryRoot(), "samples", "widgets", "proverbs.wgt");
        using var server = factory.WithWebHostBuilder(b => b.UseSetting("Widgt:FeatureDirectory", Path.Combine(AppContext.BaseDirectory, "features")));
        using (var admin = server.CreateClient())
        {
            admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
            await using var stream = File.OpenRead(package);
            using var deploy = await admin.PostAsync("/api/widgt", WidgtServerFactory.Upload(stream));
            Assert.That(deploy.StatusCode, Is.EqualTo(HttpStatusCode.Created), await deploy.Content.ReadAsStringAsync());
        }

        using var client = server.CreateClient();
        using var first = await client.GetFromJsonAsync<JsonDocument>("/widgt/example-org-widgt-proverbs/api/proverb");
        var index = first!.RootElement.GetProperty("index").GetInt32();
        Assert.That(first.RootElement.GetProperty("text").GetString(), Is.Not.Empty);

        // A language in the URL (as the dashboard adds) still reaches the feature.
        using var french = await client.GetAsync("/widgt/example-org-widgt-proverbs/locales/fr/api/proverb");
        Assert.That(french.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // ?not= never returns the same proverb twice in a row.
        for (var i = 0; i < 20; i++)
        {
            using var next = await client.GetFromJsonAsync<JsonDocument>($"/widgt/example-org-widgt-proverbs/api/proverb?not={index}");
            Assert.That(next!.RootElement.GetProperty("index").GetInt32(), Is.Not.EqualTo(index));
        }
    }

    [Test]
    public void Sample_widget_packages_match_their_sources()
    {
        // The .wgt files are committed so the demo needs no build tools; this catches a source edit without a repack
        // (dotnet run samples/widgets/pack.cs).
        var widgets = Path.Combine(RepositoryRoot(), "samples", "widgets");
        Assert.Multiple(() =>
        {
            foreach (var source in Directory.GetDirectories(Path.Combine(widgets, "src")))
            {
                var name = Path.GetFileName(source);
                using var package = ZipFile.OpenRead(Path.Combine(widgets, name + ".wgt"));
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    var entryName = Path.GetRelativePath(source, file).Replace('\\', '/');
                    if (entryName == "build.json") continue;

                    var entry = package.GetEntry(entryName);
                    Assert.That(entry, Is.Not.Null, $"{name}.wgt has no {entryName}");
                    if (entry is null) continue;

                    using var stream = entry.Open();
                    using var copy = new MemoryStream();
                    stream.CopyTo(copy);
                    Assert.That(copy.ToArray(), Is.EqualTo(File.ReadAllBytes(file)), $"{name}.wgt has an old {entryName}");
                }
            }
        });
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Widgt.slnx"))) return directory.FullName;
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }

    [Test]
    public async Task Script_source_is_never_served()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/features?featureId=test-feature&file=server.smolt");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
