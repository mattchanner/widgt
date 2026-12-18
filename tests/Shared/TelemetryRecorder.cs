// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Widgt.Tests;

/// <summary>A measurement recorded by <see cref="TelemetryRecorder"/>.</summary>
internal sealed record Measurement(string Instrument, double Value, IReadOnlyDictionary<string, object?> Tags)
{
    public object? this[string tag] => Tags.TryGetValue(tag, out var value) ? value : null;
}

/// <summary>
/// Records everything Widgt's meter and activity source emit while it is alive. Listeners are process wide, so tests
/// using it belong to the non-parallel <c>telemetry</c> collection.
/// </summary>
internal sealed class TelemetryRecorder : IDisposable
{
    private readonly MeterListener meters = new();
    private readonly ActivityListener activities;

    public TelemetryRecorder()
    {
        meters.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Widgt")
                listener.EnableMeasurementEvents(instrument);
        };
        meters.SetMeasurementEventCallback<long>((i, v, t, _) => Record(i, v, t));
        meters.SetMeasurementEventCallback<int>((i, v, t, _) => Record(i, v, t));
        meters.SetMeasurementEventCallback<double>((i, v, t, _) => Record(i, v, t));
        meters.Start();

        activities = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Widgt",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = Activities.Enqueue,
        };
        ActivitySource.AddActivityListener(activities);
    }

    public ConcurrentQueue<Measurement> Measurements { get; } = new();

    public ConcurrentQueue<Activity> Activities { get; } = new();

    /// <summary>Gets the measurements of one instrument.</summary>
    public List<Measurement> Of(string instrument) => [.. Measurements.Where(m => m.Instrument == instrument)];

    /// <summary>Polls observable instruments, such as gauges.</summary>
    public void Observe() => meters.RecordObservableInstruments();

    public void Dispose()
    {
        meters.Dispose();
        activities.Dispose();
    }

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        where T : struct
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var tag in tags)
            copy[tag.Key] = tag.Value;
        Measurements.Enqueue(new Measurement(instrument.Name, Convert.ToDouble(value), copy));
    }
}
