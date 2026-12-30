namespace MotionInsight.Core.Models;

/// <summary>
/// Represents a three-dimensional position in millimeters.
/// </summary>
public readonly record struct Position3D(
    double X,
    double Y,
    double Z)
{
    public double DistanceTo(Position3D other)
    {
        double dx = X - other.X;
        double dy = Y - other.Y;
        double dz = Z - other.Z;

        return Math.Sqrt(
            dx * dx +
            dy * dy +
            dz * dz);
    }
}