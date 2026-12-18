// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Http;
using Widgt.Core;

namespace Widgt.AspNetCore.Hosting;

/// <summary>
/// Widgt's request and server side script instruments, on <see cref="WidgtTelemetry.Meter"/> and
/// <see cref="WidgtTelemetry.Source"/>. Scripts are measured around any <c>IServerFeatureHandler</c>, so every
/// handler is covered and handlers need no telemetry code of their own.
/// </summary>
internal static class HostTelemetry
{
    private static readonly Counter<long> WidgetRequests = WidgtTelemetry.Meter.CreateCounter<long>(
        "widgt.widget.requests",
        description: "Requests to deployed widgets, by widget and status code"
    );

    private static readonly Counter<long> ScriptRuns = WidgtTelemetry.Meter.CreateCounter<long>(
        "widgt.script.runs",
        description: "Server side feature script runs, by feature and outcome"
    );

    private static readonly Histogram<double> ScriptDuration = WidgtTelemetry.Meter.CreateHistogram<double>(
        "widgt.script.duration",
        unit: "s",
        description: "How long server side feature scripts take"
    );

    /// <summary>Counts the response to a request for a deployed widget, when anything is listening.</summary>
    public static void CountWidgetRequest(HttpContext context, string slug)
    {
        if (!WidgetRequests.Enabled)
            return;

        context.Response.OnCompleted(
            static state =>
            {
                var (context, slug) = ((HttpContext, string))state;
                WidgetRequests.Add(
                    1,
                    new("widgt.slug", slug),
                    new("http.response.status_code", context.Response.StatusCode)
                );
                return Task.CompletedTask;
            },
            (context, slug)
        );
    }

    /// <summary>
    /// Runs a feature script inside a <c>widgt.script</c> activity and records its outcome: <c>handled</c>,
    /// <c>not_handled</c>, or <c>error</c> when it answered with a server error or threw. A run the client abandoned
    /// records no outcome; its activity is tagged <c>widgt.cancelled</c>.
    /// </summary>
    public static async Task<bool> TrackScriptAsync(
        HttpContext context,
        string feature,
        string slug,
        Func<Task<bool>> run
    )
    {
        using var activity = WidgtTelemetry.Source.StartActivity("widgt.script");
        activity?.SetTag("widgt.feature", feature);
        activity?.SetTag("widgt.slug", slug);
        var started = Stopwatch.GetTimestamp();
        try
        {
            var handled = await run();
            if (context.RequestAborted.IsCancellationRequested)
            {
                activity?.SetTag("widgt.cancelled", true);
                return handled;
            }

            var outcome =
                !handled ? "not_handled"
                : context.Response.StatusCode >= StatusCodes.Status500InternalServerError ? "error"
                : "handled";
            if (outcome == "error")
                activity?.SetStatus(ActivityStatusCode.Error);
            Record(feature, outcome, started);
            return handled;
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            activity?.SetTag("widgt.cancelled", true);
            throw;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            Record(feature, "error", started);
            throw;
        }
    }

    private static void Record(string feature, string outcome, long started)
    {
        var featureTag = new KeyValuePair<string, object?>("widgt.feature", feature);
        if (ScriptRuns.Enabled)
            ScriptRuns.Add(1, featureTag, new("widgt.outcome", outcome));
        if (ScriptDuration.Enabled)
            ScriptDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, featureTag);
    }
}
