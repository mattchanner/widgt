// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

namespace Widgt.AppHost.Tests;

[Collection("apphost")]
public sealed class TelemetryTests(AppHostFixture fixture)
{
    [Fact]
    public async Task Every_server_sends_telemetry_to_the_aspire_dashboard()
    {
        Docker.Require();
        var model = fixture.App.Services.GetRequiredService<DistributedApplicationModel>();

        foreach (var name in new[] { "widgt-a", "widgt-b" })
        {
            var server = (IResourceWithEnvironment)model.Resources.Single(r => r.Name == name);
#pragma warning disable CS0618 // The replacement needs a running execution context; this reads the same values.
            var environment = await server.GetEnvironmentVariableValuesAsync(DistributedApplicationOperation.Run);
#pragma warning restore CS0618
            TestContext.Current.TestOutputHelper!.WriteLine(
                string.Join("\n", environment.Keys.Where(k => k.StartsWith("OTEL", StringComparison.Ordinal)))
            );
            Assert.True(
                environment.TryGetValue("OTEL_EXPORTER_OTLP_ENDPOINT", out var endpoint)
                    && !string.IsNullOrEmpty(endpoint),
                $"{name} has no OTEL_EXPORTER_OTLP_ENDPOINT, so its traces would go nowhere."
            );
        }
    }
}
