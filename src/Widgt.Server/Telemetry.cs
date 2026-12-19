// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Widgt.Core;

namespace Widgt.Server;

internal static class Telemetry
{
    /// <summary>The standard OpenTelemetry variable naming the collector to send to.</summary>
    public const string EndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>The standard OpenTelemetry variable naming the service; "widgt" when it is not set.</summary>
    public const string ServiceNameSetting = "OTEL_SERVICE_NAME";

    /// <summary>
    /// Sends Widgt's and ASP.NET Core's traces, metrics and logs to an OpenTelemetry collector over OTLP, when
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (as Aspire sets it). Otherwise registers nothing.
    /// </summary>
    public static WebApplicationBuilder AddWidgtServerTelemetry(this WebApplicationBuilder builder)
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration[EndpointSetting]))
            return builder;

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder
            .Services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                // A host that names the service (Aspire names it after the resource) keeps its name.
                if (string.IsNullOrWhiteSpace(builder.Configuration[ServiceNameSetting]))
                    resource.AddService("widgt");
            })
            .WithTracing(tracing => tracing.AddSource(WidgtTelemetry.Name).AddAspNetCoreInstrumentation())
            .WithMetrics(metrics =>
                metrics
                    .AddMeter(WidgtTelemetry.Name)
                    .AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel")
            )
            .UseOtlpExporter();

        return builder;
    }
}
