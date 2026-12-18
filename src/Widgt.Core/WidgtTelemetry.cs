// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using Widgt.Core.Packaging;

namespace Widgt.Core;

/// <summary>
/// The traces and metrics Widgt emits, under one name. Collect them with OpenTelemetry's
/// <c>.AddSource(WidgtTelemetry.Name)</c> and <c>.AddMeter(WidgtTelemetry.Name)</c>; with no listener they cost nothing.
/// </summary>
public static class WidgtTelemetry
{
    /// <summary>The name of Widgt's activity source and meter.</summary>
    public const string Name = "Widgt";

    private static readonly string? Version = typeof(WidgtTelemetry)
        .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
        ?.InformationalVersion;

    /// <summary>Gets the source of Widgt's activities (spans).</summary>
    public static ActivitySource Source { get; } = new(Name, Version);

    /// <summary>Gets Widgt's meter.</summary>
    public static Meter Meter { get; } = new(Name, Version);

    internal static readonly Counter<long> Deployments = Meter.CreateCounter<long>(
        "widgt.deployments",
        description: "Deployments, rollbacks and removals, by operation and outcome"
    );

    internal static readonly Histogram<double> DeploymentDuration = Meter.CreateHistogram<double>(
        "widgt.deployment.duration",
        unit: "s",
        description: "How long deployments, rollbacks and removals take"
    );

    internal static readonly Counter<long> WidgetRequests = Meter.CreateCounter<long>(
        "widgt.widget.requests",
        description: "Requests for the files of deployed widgets, by widget and status code"
    );

    internal static readonly Counter<long> ScriptRuns = Meter.CreateCounter<long>(
        "widgt.script.runs",
        description: "Server side feature script runs, by feature and outcome"
    );

    internal static readonly Histogram<double> ScriptDuration = Meter.CreateHistogram<double>(
        "widgt.script.duration",
        unit: "s",
        description: "How long server side feature scripts take"
    );

    /// <summary>The outcomes of a feature script run.</summary>
    internal static class ScriptOutcome
    {
        public const string Handled = "handled";
        public const string NotHandled = "not_handled";
        public const string Error = "error";
    }

    /// <summary>
    /// Runs a server side feature script inside a <c>widgt.script</c> activity, recording its outcome (one of
    /// <see cref="ScriptOutcome"/>) and duration. A cancelled run records no outcome.
    /// </summary>
    internal static async Task<string> TrackScriptAsync(string feature, string slug, Func<Task<string>> run)
    {
        using var activity = Source.StartActivity("widgt.script");
        activity?.SetTag("widgt.feature", feature);
        activity?.SetTag("widgt.slug", slug);
        var started = Stopwatch.GetTimestamp();
        string outcome;
        try
        {
            outcome = await run();
        }
        catch (OperationCanceledException)
        {
            activity?.SetTag("widgt.cancelled", true);
            throw;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            RecordScript(feature, ScriptOutcome.Error, started);
            throw;
        }

        if (outcome == ScriptOutcome.Error)
            activity?.SetStatus(ActivityStatusCode.Error);
        RecordScript(feature, outcome, started);
        return outcome;
    }

    private static void RecordScript(string feature, string outcome, long started)
    {
        var featureTag = new KeyValuePair<string, object?>("widgt.feature", feature);
        if (ScriptRuns.Enabled)
            ScriptRuns.Add(1, featureTag, new("widgt.outcome", outcome));
        if (ScriptDuration.Enabled)
            ScriptDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, featureTag);
    }

    /// <summary>Counts a response for a deployed widget's files.</summary>
    internal static void RecordWidgetRequest(string slug, int statusCode)
    {
        if (WidgetRequests.Enabled)
            WidgetRequests.Add(1, new("widgt.slug", slug), new("http.response.status_code", statusCode));
    }

    /// <summary>
    /// Runs a deployment operation (deploy, rollback or undeploy) inside a <c>widgt.{operation}</c> activity, recording
    /// its outcome and duration. <paramref name="outcome"/> names the outcome of a run that returned.
    /// </summary>
    internal static async Task<T> TrackDeploymentAsync<T>(
        string operation,
        string? slug,
        Func<Activity?, Task<T>> run,
        Func<T, string> outcome
    )
    {
        using var activity = Source.StartActivity("widgt." + operation);
        if (slug is not null)
            activity?.SetTag("widgt.slug", slug);
        var started = Stopwatch.GetTimestamp();
        string? result = null;
        try
        {
            var value = await run(activity);
            result = outcome(value);
            return value;
        }
        catch (OperationCanceledException)
        {
            // Neither a success nor a failure: nothing to count.
            activity?.SetTag("widgt.cancelled", true);
            throw;
        }
        catch (Exception ex)
        {
            result = ex switch
            {
                PackageTooLargeException => "too_large",
                WidgetPackageException => "invalid",
                WidgetConflictException => "conflict",
                _ => "error",
            };
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
        finally
        {
            if (result is not null)
            {
                var operationTag = new KeyValuePair<string, object?>("widgt.operation", operation);
                if (Deployments.Enabled)
                    Deployments.Add(1, operationTag, new("widgt.outcome", result));
                if (DeploymentDuration.Enabled)
                    DeploymentDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, operationTag);
            }
        }
    }
}
