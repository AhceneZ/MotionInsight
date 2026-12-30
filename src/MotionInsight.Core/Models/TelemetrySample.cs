namespace MotionInsight.Core.Models;

/// <summary>
/// Represents a timestamped motion telemetry sample.
/// </summary>
public sealed record TelemetrySample(
    int Index,
    double TimeSeconds,
    Position3D CommandedPosition,
    Position3D ActualPosition,
    double CommandedVelocity,
    double ActualVelocity,
    bool IsInjectedAnomaly = false)
{
    public double TrackingError =>
        CommandedPosition.DistanceTo(ActualPosition);

    public double TrackingErrorMicrometers =>
        TrackingError * 1000.0;

    public double VelocityError =>
        Math.Abs(CommandedVelocity - ActualVelocity);
}