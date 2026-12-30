using MotionInsight.Core.Analysis;
using MotionInsight.Core.Models;
using MotionInsight.Core.Simulation;
using Xunit;

namespace MotionInsight.Core.Tests;

public class DetectionReportTests
{
    [Fact]
    public void PerfectPredictions_ReturnPerfectMetrics()
    {
        var generator = new TelemetryGenerator();

        var samples = generator.Generate(
            scenario: FaultScenario.PositionDrift);

        var predictions = samples
            .Select(s => s.IsInjectedAnomaly)
            .ToArray();

        var report = DetectionReport.Create(
            samples, predictions);

        Assert.Equal(1.0, report.Precision!.Value);
        Assert.Equal(1.0, report.Recall!.Value);
        Assert.Equal(1.0, report.F1Score!.Value);
        Assert.Equal(0, report.FalsePositives);
        Assert.Equal(0, report.FalseNegatives);
    }

    [Fact]
    public void SeparateFlags_CreateSeparateEvents()
    {
        var samples = new TelemetryGenerator()
            .Generate(sampleCount: 10);

        var predictions = new bool[10];

        predictions[0] = true;
        predictions[4] = true;
        predictions[5] = true;
        predictions[6] = true;

        var report = DetectionReport.Create(
            samples, predictions);

        Assert.Equal(2, report.Events.Count);
        Assert.Equal(1, report.Events[0].SampleCount);
        Assert.Equal(3, report.Events[1].SampleCount);
        Assert.Equal(4, report.FalsePositives);
    }

    [Fact]
    public void NormalRun_NoFlags_ReturnsZeroFalsePositiveRate()
    {
        var samples = new TelemetryGenerator()
            .Generate();

        var predictions = new bool[samples.Count];

        var report = DetectionReport.Create(
            samples, predictions);

        Assert.Equal(0.0, report.FalsePositiveRate!.Value);
        Assert.Empty(report.Events);
        Assert.Null(report.Recall);
    }

    [Fact]
    public void FinalSample_IsIncludedInEvent()
    {
        var samples = new TelemetryGenerator()
            .Generate(sampleCount: 10);

        var predictions = new bool[10];

        predictions[8] = true;
        predictions[9] = true;

        var report = DetectionReport.Create(
            samples, predictions);

        Assert.Single(report.Events);
        Assert.Equal(9, report.Events[0].EndIndex);
    }
}