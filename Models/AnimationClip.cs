namespace BoneAnim2D.Models;

public class BoneTrack
{
    public string BoneId { get; set; } = string.Empty;
    public List<BoneKeyframe> Keyframes { get; set; } = new();
}

public class IkKeyframe
{
    public double Time { get; set; }
    public double TargetX { get; set; }
    public double TargetY { get; set; }
    public bool BendPositive { get; set; } = true;
    public EasingType Easing { get; set; } = EasingType.Linear;

    public IkKeyframe Clone() => new()
    {
        Time = Time,
        TargetX = TargetX,
        TargetY = TargetY,
        BendPositive = BendPositive,
        Easing = Easing
    };
}

public class IkTrack
{
    public string ConstraintId { get; set; } = string.Empty;
    public List<IkKeyframe> Keyframes { get; set; } = new();
}

public class SpriteVisibilityKeyframe
{
    public double Time { get; set; }
    public bool Visible { get; set; } = true;
    public double Alpha { get; set; } = 1.0;
    public double? OffsetX { get; set; }
    public double? OffsetY { get; set; }
    public double? ScaleX { get; set; }
    public double? ScaleY { get; set; }
    public EasingType Easing { get; set; } = EasingType.Linear;

    public SpriteVisibilityKeyframe Clone() => new()
    {
        Time = Time,
        Visible = Visible,
        Alpha = Alpha,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        ScaleX = ScaleX,
        ScaleY = ScaleY,
        Easing = Easing
    };
}

public class SpriteVisibilityTrack
{
    public string SpriteId { get; set; } = string.Empty;
    public List<SpriteVisibilityKeyframe> Keyframes { get; set; } = new();
}

public class AnimationClip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Idle";
    public double Duration { get; set; } = 1.0; // Seconds
    public int Fps { get; set; } = 24;
    public bool Loop { get; set; } = true;

    // Optional Loop Section (in frames)
    public bool UseLoopRange { get; set; } = false;
    public int LoopStartFrame { get; set; } = 0;
    public int LoopEndFrame { get; set; } = 24;

    public List<BoneTrack> Tracks { get; set; } = new();
    public List<IkTrack> IkTracks { get; set; } = new();
    public List<SpriteVisibilityTrack> SpriteTracks { get; set; } = new();

    public int TotalFrames => Math.Max(1, (int)Math.Round(Duration * Math.Max(1, Fps)));

    public double FrameToTime(int frame) => frame / (double)Math.Max(1, Fps);

    public int TimeToFrame(double time) => (int)Math.Round(time * Math.Max(1, Fps));

    public BoneTrack GetOrCreateTrack(string boneId)
    {
        var track = Tracks.FirstOrDefault(t => t.BoneId == boneId);
        if (track == null)
        {
            track = new BoneTrack { BoneId = boneId };
            Tracks.Add(track);
        }
        return track;
    }

    public BoneTrack? FindTrack(string boneId) => Tracks.FirstOrDefault(t => t.BoneId == boneId);

    public IkTrack GetOrCreateIkTrack(string constraintId)
    {
        var track = IkTracks.FirstOrDefault(t => t.ConstraintId == constraintId);
        if (track == null)
        {
            track = new IkTrack { ConstraintId = constraintId };
            IkTracks.Add(track);
        }
        return track;
    }

    public IkTrack? FindIkTrack(string constraintId) => IkTracks.FirstOrDefault(t => t.ConstraintId == constraintId);

    public SpriteVisibilityTrack GetOrCreateSpriteTrack(string spriteId)
    {
        var track = SpriteTracks.FirstOrDefault(t => t.SpriteId == spriteId);
        if (track == null)
        {
            track = new SpriteVisibilityTrack { SpriteId = spriteId };
            SpriteTracks.Add(track);
        }
        return track;
    }

    public SpriteVisibilityTrack? FindSpriteTrack(string spriteId) => SpriteTracks.FirstOrDefault(t => t.SpriteId == spriteId);

    public override string ToString() => Name;
}
