using System.Windows;
using System.Windows.Media;

namespace BoneAnim2D.Engine;

/// <summary>
/// Local bone pose (either from setup pose or evaluated at a specific animation time).
/// </summary>
public struct LocalPose
{
    public double X;
    public double Y;
    public double Rotation; // Degrees
    public double ScaleX;
    public double ScaleY;

    public LocalPose(double x, double y, double rotation, double scaleX, double scaleY)
    {
        X = x;
        Y = y;
        Rotation = rotation;
        ScaleX = scaleX;
        ScaleY = scaleY;
    }
}

/// <summary>
/// Computed world-space transform for a bone after Forward Kinematics.
/// </summary>
public class WorldBoneTransform
{
    public string BoneId { get; init; } = string.Empty;
    public LocalPose Local { get; init; }
    public Matrix WorldMatrix { get; init; }
    public Matrix ParentWorldMatrix { get; init; }
    public Point WorldOrigin { get; init; }
    public Point WorldTip { get; init; }
    public double WorldRotation { get; init; } // Degrees
}
