using MotionInsight.Core.Models;

namespace MotionInsight.Core.Simulation;

/// <summary>
/// Generates synthetic motion telemetry under normal
/// and abnormal operating conditions.
/// </summary>
public sealed class TelemetryGenerator
{
    private const double Radius = 20.0;
    private const double AngularVelocity = 1.2;
    private const double VerticalSpeed = 1.0;

    public IReadOnlyList<TelemetrySample> Generate(
        int sampleCount = 1000,
        double sampleRate = 100.0,
        FaultScenario scenario = FaultScenario.Normal,
        int? seed = null)
    {
        if (sampleCount < 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleCount));
        }

        if (!double.IsFinite(sampleRate) || sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sampleRate));
        }

        if (!Enum.IsDefined(scenario))
        {
            throw new ArgumentOutOfRangeException(
                nameof(scenario));
        }

        var samples = new List<TelemetrySample>(sampleCount);

        double dt = 1.0 / sampleRate;
        double duration = (sampleCount - 1) * dt;

        // Reproducible variations between independent runs.
        Random? random = seed.HasValue
            ? new Random(seed.Value)
            : null;

        double phaseX = random is null
            ? 0.0 : random.NextDouble() * 2.0 * Math.PI;

        double phaseY = random is null
            ? 0.0 : random.NextDouble() * 2.0 * Math.PI;

        double phaseZ = random is null
            ? 0.0 : random.NextDouble() * 2.0 * Math.PI;

        double amplitudeX = random is null
            ? 1.0 : 0.85 + 0.30 * random.NextDouble();

        double amplitudeY = random is null
            ? 1.0 : 0.85 + 0.30 * random.NextDouble();

        double amplitudeZ = random is null
            ? 1.0 : 0.85 + 0.30 * random.NextDouble();

        Position3D previousCommanded = default;
        Position3D previousActual = default;

        for (int i = 0; i < sampleCount; i++)
        {
            double time = i * dt;
            double progress = time / duration;

            var commanded = GenerateReferencePosition(time);

            var actual = commanded;

            double drift = 0.0;
            double vibration = 0.0;
            double envelope = 0.0;

            // Inject controlled synthetic faults.
            switch (scenario)
            {
                case FaultScenario.PositionDrift:

                    envelope = SmoothEnvelope(
                        progress, 0.25, 0.55);

                    drift = 0.080 * envelope;

                    break;

                case FaultScenario.MechanicalVibration:

                    envelope = SmoothEnvelope(
                        progress, 0.40, 0.65);

                    vibration = 0.035
                        * envelope
                        * Math.Sin(2.0 * Math.PI * 12.0 * time);

                    break;

                case FaultScenario.FeedRateAnomaly:

                    envelope = SmoothEnvelope(
                        progress, 0.60, 0.85);

                    double delay = 0.015 * envelope;

                    actual = GenerateReferencePosition(
                        time - delay);

                    break;
            }

            // Add normal tracking deviations and injected faults.
            actual = new Position3D(
                actual.X
                    + 0.003 * amplitudeX
                    * Math.Sin(7.0 * time + phaseX)
                    + drift,

                actual.Y
                    + 0.002 * amplitudeY
                    * Math.Cos(5.0 * time + phaseY),

                actual.Z
                    + 0.001 * amplitudeZ
                    * Math.Sin(3.0 * time + phaseZ)
                    + vibration);

            // Estimate velocity using finite differences.
            double commandedVelocity = i == 0
                ? Math.Sqrt(
                    Math.Pow(Radius * AngularVelocity, 2) +
                    Math.Pow(VerticalSpeed, 2))
                : commanded.DistanceTo(previousCommanded) / dt;

            double actualVelocity = i == 0
                ? commandedVelocity
                : actual.DistanceTo(previousActual) / dt;

            bool isInjectedAnomaly = envelope > 0.0;

            samples.Add(new TelemetrySample(
                i,
                time,
                commanded,
                actual,
                commandedVelocity,
                actualVelocity,
                isInjectedAnomaly));

            previousCommanded = commanded;
            previousActual = actual;
        }

        return samples.AsReadOnly();
    }

    /// <summary>
    /// Generates the commanded helical trajectory.
    /// </summary>
    private static Position3D GenerateReferencePosition(double time)
    {
        return new Position3D(
            Radius * Math.Cos(AngularVelocity * time),
            Radius * Math.Sin(AngularVelocity * time),
            VerticalSpeed * time);
    }

    /// <summary>
    /// Creates a smooth fault activation envelope.
    /// </summary>
    private static double SmoothEnvelope(
        double progress,
        double start,
        double end)
    {
        if (progress <= start || progress >= end)
        {
            return 0.0;
        }

        double normalized =
            (progress - start) / (end - start);

        return Math.Pow(
            Math.Sin(Math.PI * normalized), 2);
    }
}