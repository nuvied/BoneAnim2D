namespace BoneAnim2D.Models;

public enum EasingType
{
    Linear,
    EaseInOut,
    EaseIn,
    EaseOut,
    Step
}

public class BoneKeyframe
{
    public double Time { get; set; } // Seconds
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; } // Degrees
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public EasingType Easing { get; set; } = EasingType.Linear;

    public BoneKeyframe Clone() => new()
    {
        Time = Time,
        X = X,
        Y = Y,
        Rotation = Rotation,
        ScaleX = ScaleX,
        ScaleY = ScaleY,
        Easing = Easing
    };
}
