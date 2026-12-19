// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Widgt.Tests;

namespace Widgt.Server.Tests;

[CollectionDefinition("telemetry", DisableParallelization = true)]
public sealed class TelemetryCollection;

[Collection("telemetry")]
public sealed class TelemetryTests : IDisposable
{
    private readonly TelemetryRecorder recorder = new();

    public void Dispose() => recorder.Dispose();

    private static async Task DeployAsync(WidgtServerFactory factory, string id, string extra = "")
    {
        using var admin = factory.CreateClient(withApiKey: true);
        using var deploy = await admin.PostAsync(
            "/api/widgt",
            WidgtServerFactory.Upload(TestPackages.Simple(id, extra))
        );
        Expect.Equal(HttpStatusCode.Created, deploy.StatusCode, await deploy.Content.ReadAsStringAsync());
    }

    private async Task<List<Measurement>> WaitForAsync(string instrument, int count)
    {
        // Request counts are recorded when the response completes, just after the client sees it.
        for (var i = 0; i < 100 && recorder.Of(instrument).Count < count; i++)
            await Task.Delay(20);
        return recorder.Of(instrument);
    }

    [Fact]
    public async Task Widget_requests_are_counted_by_slug_and_status()
    {
        using var factory = new WidgtServerFactory();
        await DeployAsync(factory, "http://e/counted");
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/widgt/e-counted/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/widgt/e-counted/missing.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/widgt/e-nobody/index.html")).StatusCode);

        var requests = await WaitForAsync("widgt.widget.requests", 2);
        Assert.Equal(
            ["e-counted:200", "e-counted:404"],
            requests.Select(m => $"{m["widgt.slug"]}:{m["http.response.status_code"]}").Order()
        );
    }

    [Fact]
    public async Task Script_runs_are_counted()
    {
        using var factory = new WidgtServerFactory(smolt: true);
        await DeployAsync(factory, "http://e/scripted", "<feature name=\"test-feature\"/>");
        using var client = factory.CreateClient();

        await client.GetAsync("/widgt/e-scripted/api/echo");
        await client.GetAsync("/widgt/e-scripted/api/broken");
        await client.GetAsync("/widgt/e-scripted/api/sandbox?try=pass");

        Assert.Equal(
            ["test-feature:error", "test-feature:handled", "test-feature:not_handled"],
            recorder.Of("widgt.script.runs").Select(m => $"{m["widgt.feature"]}:{m["widgt.outcome"]}").Order()
        );
        Assert.Equal(3, recorder.Of("widgt.script.duration").Count);
        Assert.Contains(recorder.Activities, a =>
            a.OperationName == "widgt.script" && (string?)a.GetTagItem("widgt.slug") == "e-scripted"
        );
    }

    [Fact]
    public async Task A_script_cancelled_by_the_client_is_not_an_error()
    {
        using var baseFactory = new WidgtServerFactory(smolt: true);
        // Enough steps that the loop runs until the client gives up, rather than stopping at the step limit.
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Widgt:Scripting:SmoltLimits:MaxSteps", "2000000000")
        );
        using (var admin = factory.CreateClient())
        {
            admin.DefaultRequestHeaders.Add(Widgt.Contracts.WidgtProtocol.ApiKeyHeader, WidgtServerFactory.ApiKey);
            using var deploy = await admin.PostAsync(
                "/api/widgt",
                WidgtServerFactory.Upload(TestPackages.Simple("http://e/abandoned", "<feature name=\"test-feature\"/>"))
            );
            Assert.Equal(HttpStatusCode.Created, deploy.StatusCode);
        }
        using var client = factory.CreateClient();

        using var abandon = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAsync("/widgt/e-abandoned/api/sandbox?try=loop", abandon.Token)
        );

        Activity? script = null;
        for (var i = 0; i < 150 && script is null; i++)
        {
            script = recorder.Activities.FirstOrDefault(a => a.OperationName == "widgt.script");
            await Task.Delay(20);
        }

        Assert.NotNull(script);
        Assert.Equal(true, script.GetTagItem("widgt.cancelled"));
        Assert.NotEqual(ActivityStatusCode.Error, script.Status);
        Assert.Empty(recorder.Of("widgt.script.runs"));
    }

    [Fact]
    public async Task The_number_of_deployed_widgets_is_observable()
    {
        using var factory = new WidgtServerFactory();
        await DeployAsync(factory, "http://e/gauge-one");
        await DeployAsync(factory, "http://e/gauge-two");

        recorder.Observe();

        Assert.Contains(recorder.Of("widgt.widgets.deployed"), m => m.Value == 2);
    }
}

public sealed class TelemetryExportTests
{
    [Fact]
    public void No_endpoint_registers_nothing()
    {
        using var factory = new WidgtServerFactory();
        Assert.Null(factory.Services.GetService<OpenTelemetry.Trace.TracerProvider>());
        Assert.Null(factory.Services.GetService<OpenTelemetry.Metrics.MeterProvider>());
    }

    [Fact]
    public void An_endpoint_registers_the_sdk()
    {
        using var factory = new WidgtServerFactory();
        using var exporting = factory.WithWebHostBuilder(b =>
            b.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4317")
        );
        Assert.NotNull(exporting.Services.GetService<OpenTelemetry.Trace.TracerProvider>());
        Assert.NotNull(exporting.Services.GetService<OpenTelemetry.Metrics.MeterProvider>());
    }

    [Fact]
    public void The_service_is_called_widgt_by_default()
    {
        Assert.Equal("widgt", ServiceName(null));
    }

    [Fact]
    public void A_service_name_from_the_host_wins()
    {
        // Aspire names each server after its resource, so the dashboard can tell widgt-a from widgt-b.
        Assert.Equal("widgt-a", ServiceName("widgt-a"));
    }

    private static string? ServiceName(string? configured)
    {
        using var factory = new WidgtServerFactory();
        using var exporting = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4317");
            if (configured is not null)
                b.UseSetting("OTEL_SERVICE_NAME", configured);
        });
        var tracing = exporting.Services.GetRequiredService<OpenTelemetry.Trace.TracerProvider>();
        return OpenTelemetry
                .ProviderExtensions.GetResource(tracing)
                .Attributes.FirstOrDefault(a => a.Key == "service.name")
                .Value as string;
    }
}
