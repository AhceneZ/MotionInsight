using System;
using System.Collections.Generic;
using System.Linq;
using MotionInsight.Core.Models;
using MotionInsight.Core.Simulation;

namespace MotionInsight.App.ViewModels;

/// <summary>
/// Provides motion telemetry and computed metrics
/// to the main application view.
/// </summary>
public sealed class MainViewModel
{
    public IReadOnlyList<TelemetrySample> Samples { get; }

    public int SampleCount => Samples.Count;

    public double MaxTrackingErrorMicrometers =>
        Samples.Max(s => s.TrackingErrorMicrometers);

    public double MeanTrackingErrorMicrometers =>
        Samples.Average(s => s.TrackingErrorMicrometers);

    public double MeanVelocity =>
        Samples.Average(s => s.ActualVelocity);

    public double DurationSeconds =>
        Samples[^1].TimeSeconds - Samples[0].TimeSeconds;

    public MainViewModel(
        FaultScenario scenario = FaultScenario.Normal)
    {
        var generator = new TelemetryGenerator();

        Samples = generator.Generate(
            sampleCount: 1000,
            sampleRate: 100.0,
            scenario: scenario);
    }
}