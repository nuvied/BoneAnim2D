namespace BoneAnim2D.Models;

public class SpriteBoneBinding
{
    public string BoneId { get; set; } = string.Empty;
    public double InfluenceRadius { get; set; } = 65.0; // Capsule weight area radius in world units
    public double WeightMultiplier { get; set; } = 1.0;

    // Captured Setup/Bind-pose bone world matrix & segment
    public double BindM11 { get; set; } = 1.0;
    public double BindM12 { get; set; } = 0.0;
    public double BindM21 { get; set; } = 0.0;
    public double BindM22 { get; set; } = 1.0;
    public double BindOffsetX { get; set; } = 0.0;
    public double BindOffsetY { get; set; } = 0.0;

    public double BindOriginX { get; set; }
    public double BindOriginY { get; set; }
    public double BindTipX { get; set; }
    public double BindTipY { get; set; }
    public double BindScaleX { get; set; } = 1.0;
    public double BindScaleY { get; set; } = 1.0;
}

public class VertexWeightPaint
{
    public int VertexIndex { get; set; }
    public string BoneId { get; set; } = string.Empty;
    public double Weight { get; set; }
}

public class SpriteAttachment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Sprite";
    public string? BoneId { get; set; }

    /// <summary>
    /// Embedded PNG/image bytes as Base64 so project files are 100% self-contained.
    /// </summary>
    public string ImageBase64 { get; set; } = string.Empty;

    /// <summary>
    /// Original disk path (and optional atlas rect) so the texture can be reloaded in one click
    /// without altering position, rotation, scale, pivot, or bone attachment.
    /// </summary>
    public string? SourcePath { get; set; }
    public int SourceRectX { get; set; }
    public int SourceRectY { get; set; }
    public int SourceRectW { get; set; }
    public int SourceRectH { get; set; }

    // Local transform relative to attached bone
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double Rotation { get; set; } // Degrees
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;

    // Normalized pivot (0..1), default center (0.5, 0.5)
    public double PivotX { get; set; } = 0.5;
    public double PivotY { get; set; } = 0.5;

    public int ZOrder { get; set; }
    public bool Visible { get; set; } = true;
    public double Alpha { get; set; } = 1.0; // Setup/default opacity (0.0..1.0)

    // --- Advanced 2D Mesh Deformation & Skinning ---
    public bool UseMeshDeform { get; set; } = false;
    public int MeshCols { get; set; } = 8;
    public int MeshRows { get; set; } = 8;
    public double WeightFalloff { get; set; } = 2.5;

    // Volume-preserving squash & stretch / foreshortening
    public bool PreserveVolumeSquash { get; set; } = false;
    public double SquashStrength { get; set; } = 0.6;

    // Captured sprite world matrix at bind time
    public bool HasBindPose { get; set; } = false;
    public double SpriteBindM11 { get; set; } = 1.0;
    public double SpriteBindM12 { get; set; } = 0.0;
    public double SpriteBindM21 { get; set; } = 0.0;
    public double SpriteBindM22 { get; set; } = 1.0;
    public double SpriteBindOffsetX { get; set; } = 0.0;
    public double SpriteBindOffsetY { get; set; } = 0.0;

    public List<SpriteBoneBinding> Bindings { get; set; } = new();
    public List<VertexWeightPaint> PaintedWeights { get; set; } = new();

    public override string ToString() => UseMeshDeform ? $"{Name} [Mesh]" : Name;
}
