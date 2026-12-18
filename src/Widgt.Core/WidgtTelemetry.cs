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
