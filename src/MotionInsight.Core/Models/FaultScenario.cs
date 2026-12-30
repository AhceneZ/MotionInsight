namespace MotionInsight.Core.Models;

/// <summary>
/// Defines the supported synthetic motion scenarios.
/// </summary>
public enum FaultScenario
{
    Normal,
    PositionDrift,
    MechanicalVibration,
    FeedRateAnomaly
}