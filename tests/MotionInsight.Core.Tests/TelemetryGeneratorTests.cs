using MotionInsight.Core.Models;
using MotionInsight.Core.Simulation;
using Xunit;

namespace MotionInsight.Core.Tests;

public class TelemetryGeneratorTests
{
    [Fact]
    public void DistanceTo_ReturnsEuclideanDistance()
    {
        var a = new Position3D(0, 0, 0);
        var b = new Position3D(3, 4, 0);

        Assert.Equal(5.0, a.DistanceTo(b), 8);
    }

    [Fact]
    public void Generate_ReturnsRequestedSampleCount()
    {
        var generator = new TelemetryGenerator();

        var samples = generator.Generate(1000);

        Assert.Equal(1000, samples.Count);
    }

    [Fact]
    public void Generate_UsesCorrectSamplingInterval()
    {
        var generator = new TelemetryGenerator();

        var samples = generator.Generate(100, 100.0);

        double dt = samples[1].TimeSeconds
                  - samples[0].TimeSeconds;

        Assert.Equal(0.01, dt, 8);
    }

    [Fact]
    public void Generate_NormalTrackingErrorIsBelowFourMicrometers()
    {
        var generator = new TelemetryGenerator();

        var samples = generator.Generate();

        Assert.All(samples, sample =>
        {
            Assert.InRange(
                sample.TrackingErrorMicrometers,
                0.0,
                4.0);
        });
    }

    [Fact]
    public void Generate_InvalidSampleRate_ThrowsException()
    {
        var generator = new TelemetryGenerator();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => generator.Generate(100, 0));
    }
}