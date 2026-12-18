// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Widgt.Contracts;
using Widgt.Tests;

namespace Widgt.Server.Tests;

public class HostScriptTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private readonly WidgtServerFactory factory = fixture.Factory;

    private static string ShippedFeatures => Path.Combine(AppContext.BaseDirectory, "features");

    [Theory]
    [InlineData(WidgtProtocol.PubSubHostScript, "WidgtPubSub")]
    [InlineData(WidgtProtocol.HostComponentScript, "widgt-widget")]
    [InlineData(WidgtProtocol.SignalRScript, "HubConnectionBuilder")]
    public async Task Serves_the_scripts_for_host_pages(string path, string marker)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/" + path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Contains(marker, await response.Content.ReadAsStringAsync());
        Assert.NotNull(response.Headers.ETag);

        // Revalidation answers 304, so host pages pick up a new script after an upgrade without refetching it each time.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/widgt/" + path);
        request.Headers.IfNoneMatch.Add(response.Headers.ETag);
        using var revalidated = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
    }

    [Fact]
    public async Task The_broker_script_path_never_reaches_a_widget()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/widgt/_host/index.html");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_shipped_feature_adds_its_script_to_widgets_that_ask_for_it()
    {
        Assert.SkipUnless(
            Directory.Exists(Path.Combine(ShippedFeatures, "pubsub")),
            "The server's features are not in the test output."
        );

        using var server = factory.WithWebHostBuilder(b => b.UseSetting("Widgt:FeatureDirectory", ShippedFeatures));
        using (var admin = server.CreateClient())
        {
            admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
            var package = TestPackages.Simple("http://e/talker", $"<feature name=\"{WidgtProtocol.PubSubFeature}\"/>");
            using var deploy = await admin.PostAsync("/api/widgt", WidgtServerFactory.Upload(package));
            Expect.Equal(HttpStatusCode.Created, deploy.StatusCode, await deploy.Content.ReadAsStringAsync());
        }

        using var client = server.CreateClient();
        var html = await client.GetStringAsync("/widgt/e-talker/index.html");
        var src = $"/features?featureId={Uri.EscapeDataString(WidgtProtocol.PubSubFeature)}&amp;file=pubsub.js";
        Assert.Contains(src, html);

        var script = await client.GetStringAsync(src.Replace("&amp;", "&", StringComparison.Ordinal));
        Assert.Contains("window.widgt.pubsub", script);
    }

    [Theory]
    [InlineData("messages")]
    [InlineData("life")]
    public async Task Sample_widgets_using_pubsub_deploy_with_the_shipped_features(string name)
    {
        using var server = factory.WithWebHostBuilder(b => b.UseSetting("Widgt:FeatureDirectory", ShippedFeatures));
        using var admin = server.CreateClient();
        admin.DefaultRequestHeaders.Add(WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);

        await using var stream = File.OpenRead(Repository.Sample(name));
        using var deploy = await admin.PostAsync("/api/widgt", WidgtServerFactory.Upload(stream));
        Expect.Equal(HttpStatusCode.Created, deploy.StatusCode, await deploy.Content.ReadAsStringAsync());
    }
}
