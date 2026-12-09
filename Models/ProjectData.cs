namespace BoneAnim2D.Models;

public enum SpritesheetLayout
{
    HorizontalStrip,
    VerticalStrip,
    Grid
}

public enum ExportFitMode
{
    ClipToFrame,
    ExtendFrameToFit,
    ScaleToFit
}

public enum PixelPaletteMode
{
    None,
    Preset,
    AutoExtract,
    Posterize,
    Custom
}

public enum PixelOutlineMode
{
    None,
    FourWay,
    EightWay
}

public enum PixelSamplingMode
{
    PointSample,
    RotSpriteEPX,
    RotSpriteSupersample
}

public class PixelArtSettings
{
    public bool Enabled { get; set; } = false;
    public int PixelScale { get; set; } = 4;            // Downscale factor (1..16)
    public bool UpscaleToFrameSize { get; set; } = false; // False = native crisp low-res; True = nearest-neighbor upscale back
    public int AlphaThreshold { get; set; } = 128;      // 1..254 crisp alpha cutoff

    // Advanced Rotation & Pixel Art Edge/Corner Cleanup
    public bool CleanupEnabled { get; set; } = true;
    public PixelSamplingMode SamplingMode { get; set; } = PixelSamplingMode.RotSpriteSupersample;
    public double CornerCoverage { get; set; } = 0.55;  // 0.15..0.90 subpixel coverage cutoff (higher trims protruding corner pixels)
    public int BumpClipLevel { get; set; } = 2;         // 0=Off, 1=Flat Warts, 2=Corner Spurs+Warts, 3=Aggressive All 1px Tips
    public int CleanupPasses { get; set; } = 1;         // 1..3 morphological passes
    public bool FillNotches { get; set; } = true;       // Heal 1px pinholes & 1px flat-edge missing teeth
    public bool CleanInteriorNoise { get; set; } = true; // Remove isolated 1px interior color specks
    public bool ChamferOutlineCorners { get; set; } = true; // Strip blocky 90-deg L-corner double pixels on outlines

    public PixelPaletteMode PaletteMode { get; set; } = PixelPaletteMode.None;
    public string PresetPaletteName { get; set; } = "Sweetie 16";
    public int MaxColors { get; set; } = 16;            // For AutoExtract (2..64) or Posterize levels (2..16)
    public List<string> CustomPaletteHex { get; set; } = new();

    public bool OrderedDithering { get; set; } = false;
    public double DitherStrength { get; set; } = 0.25;  // 0.0..1.0

    // Pixelator-style color & shading controls
    public double Brightness { get; set; } = 0.0;       // -0.5..0.5
    public double Contrast { get; set; } = 1.0;         // 0.5..2.0
    public double Saturation { get; set; } = 1.0;       // 0.0..2.0
    public int ShadingSteps { get; set; } = 0;          // 0 = off, 2..12 = cel/luminance bands

    public PixelOutlineMode OutlineMode { get; set; } = PixelOutlineMode.None;
    public int OutlineThickness { get; set; } = 1;      // 1..3
    public string OutlineColorHex { get; set; } = "#14101C";
    public bool AutoTintOutline { get; set; } = false;
    public bool OutlineEachPart { get; set; } = false;  // Per-limb crisp 1px outline before compositing
    public int OutputScale { get; set; } = 1;           // Integer nearest-neighbor export multiplier (1..8)
}

public class ExportSettings
{
    public int FrameWidth { get; set; } = 256;
    public int FrameHeight { get; set; } = 256;
    public int ExportFps { get; set; } = 12;
    public SpritesheetLayout Layout { get; set; } = SpritesheetLayout.Grid;
    public int GridColumns { get; set; } = 4;
    public int Padding { get; set; } = 2;
    public double CameraX { get; set; } = 0;
    public double CameraY { get; set; } = -40;
    public double Zoom { get; set; } = 1.0;
    public double CharacterOffsetX { get; set; } = 0; // Independent character nudge inside export frame
    public double CharacterOffsetY { get; set; } = 0;
    public ExportFitMode FitMode { get; set; } = ExportFitMode.ClipToFrame;
    public bool AutoFit { get; set; } = false; // Legacy compatibility
    public bool TextureFiltering { get; set; } = false;
    public PixelArtSettings PixelArt { get; set; } = new();
}

public class IkConstraint
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "IK";
    public string UpperBoneId { get; set; } = string.Empty;
    public string LowerBoneId { get; set; } = string.Empty;
    public double TargetX { get; set; }
    public double TargetY { get; set; }
    public bool BendPositive { get; set; } = true;
    public bool Enabled { get; set; } = true;

    public override string ToString() => $"{Name} ({(Enabled ? "ON" : "OFF")})";
}

public class ProjectData
{
    public string Version { get; set; } = "1.0";
    public string Name { get; set; } = "Untitled Rig";
    public List<Bone> Bones { get; set; } = new();
    public List<SpriteAttachment> Sprites { get; set; } = new();
    public List<IkConstraint> IkConstraints { get; set; } = new();
    public List<AnimationClip> Animations { get; set; } = new();
    public ExportSettings ExportSettings { get; set; } = new();
    public double GroundY { get; set; } = 95.0;
}
