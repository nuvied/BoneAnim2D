namespace BoneAnim2D.Models;

public class Bone
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Bone";
    public string? ParentId { get; set; }

    // Rest / Setup Pose (local to parent)
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; } // Degrees
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public double Length { get; set; } = 60.0;
    public string ColorHex { get; set; } = "#4A9EFF";
    public bool Visible { get; set; } = true;

    public override string ToString() => Name;
}
