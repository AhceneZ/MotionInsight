using MotionInsight.Core.Models;
using MotionInsight.Core.Simulation;
using Xunit;

namespace MotionInsight.Core.Tests;

public class FaultScenarioTests
{
    private readonly TelemetryGenerator _generator = new();

    [Fact]
    public void NormalOperation_ContainsNoInjectedAnomalies()
    {
        var samples = _generator.Generate(
            scenario: FaultScenario.Normal);

        Assert.All(samples, sample =>
            Assert.False(sample.IsInjectedAnomaly));
    }

    [Theory]
    [InlineData(FaultScenario.PositionDrift)]
    [InlineData(FaultScenario.MechanicalVibration)]
    [InlineData(FaultScenario.FeedRateAnomaly)]
    public void FaultScenario_ContainsInjectedAnomalies(
        FaultScenario scenario)
    {
        var samples = _generator.Generate(
            scenario: scenario);

        Assert.Contains(samples,
            sample => sample.IsInjectedAnomaly);

        Assert.Contains(samples,
            sample => !sample.IsInjectedAnomaly);
    }

    [Fact]
    public void PositionDrift_IncreasesTrackingError()
    {
        var samples = _generator.Generate(
            scenario: FaultScenario.PositionDrift);

        Assert.True(
            samples.Max(s => s.TrackingErrorMicrometers) > 40.0);
    }

    [Fact]
    public void MechanicalVibration_IncreasesTrackingError()
    {
        var samples = _generator.Generate(
            scenario: FaultScenario.MechanicalVibration);

        Assert.True(
            samples.Max(s => s.TrackingErrorMicrometers) > 20.0);
    }

    [Fact]
    public void FeedRateAnomaly_IncreasesVelocityError()
    {
        var samples = _generator.Generate(
            scenario: FaultScenario.FeedRateAnomaly);

        Assert.True(
            samples.Max(s => s.VelocityError) > 0.1);
    }
}