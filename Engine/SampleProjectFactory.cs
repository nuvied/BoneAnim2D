using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

public static class SampleProjectFactory
{
    public static ProjectData CreateEmpty()
    {
        var root = new Bone
        {
            Id = "root",
            Name = "Root",
            X = 0,
            Y = 0,
            Rotation = -90,
            Length = 60,
            ColorHex = "#4A9EFF"
        };

        var clip = new AnimationClip
        {
            Name = "Idle",
            Duration = 1.0,
            Fps = 24,
            Loop = true
        };

        return new ProjectData
        {
            Name = "New Rig",
            Bones = new List<Bone> { root },
            Sprites = new List<SpriteAttachment>(),
            Animations = new List<AnimationClip> { clip }
        };
    }

    /// <summary>
    /// Creates a ready-to-use demo character rig with procedural PNG sprites and a Wave animation.
    /// </summary>
    public static ProjectData CreateDemoRig()
    {
        var project = new ProjectData { Name = "Demo Character" };

        var root = new Bone { Id = "root", Name = "Root", X = 0, Y = 40, Rotation = -90, Length = 35, ColorHex = "#E5C07B" };
        var torso = new Bone { Id = "torso", Name = "Torso", ParentId = "root", X = 35, Y = 0, Rotation = 0, Length = 65, ColorHex = "#4A9EFF" };
        var head = new Bone { Id = "head", Name = "Head", ParentId = "torso", X = 68, Y = 0, Rotation = 0, Length = 42, ColorHex = "#98C379" };

        var armL = new Bone { Id = "arm_l", Name = "Arm_L", ParentId = "torso", X = 56, Y = -22, Rotation = 140, Length = 44, ColorHex = "#C678DD" };
        var forearmL = new Bone { Id = "forearm_l", Name = "Forearm_L", ParentId = "arm_l", X = 44, Y = 0, Rotation = -20, Length = 38, ColorHex = "#C678DD" };

        var armR = new Bone { Id = "arm_r", Name = "Arm_R", ParentId = "torso", X = 56, Y = 22, Rotation = -140, Length = 44, ColorHex = "#56B6C2" };
        var forearmR = new Bone { Id = "forearm_r", Name = "Forearm_R", ParentId = "arm_r", X = 44, Y = 0, Rotation = 25, Length = 38, ColorHex = "#56B6C2" };

        var legL = new Bone { Id = "leg_l", Name = "Leg_L", ParentId = "root", X = 26, Y = -14, Rotation = 175, Length = 52, ColorHex = "#E06C75" };
        var legR = new Bone { Id = "leg_r", Name = "Leg_R", ParentId = "root", X = 26, Y = 14, Rotation = -175, Length = 52, ColorHex = "#E06C75" };

        project.Bones.AddRange(new[] { root, torso, head, armL, forearmL, armR, forearmR, legL, legR });

        // Procedural crisp PNG sprites attached to bones
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_leg_l",
            Name = "Leg_L.png",
            BoneId = legL.Id,
            ImageBase64 = CreateRoundedPartPng(62, 22, Color.FromRgb(64, 78, 108), Color.FromRgb(40, 48, 68)),
            OffsetX = 24,
            OffsetY = 0,
            PivotX = 0.5,
            PivotY = 0.5,
            ZOrder = 1
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_leg_r",
            Name = "Leg_R.png",
            BoneId = legR.Id,
            ImageBase64 = CreateRoundedPartPng(62, 22, Color.FromRgb(78, 94, 128), Color.FromRgb(45, 55, 76)),
            OffsetX = 24,
            OffsetY = 0,
            PivotX = 0.5,
            PivotY = 0.5,
            ZOrder = 2
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_arm_l",
            Name = "Arm_L.png",
            BoneId = armL.Id,
            ImageBase64 = CreateRoundedPartPng(52, 18, Color.FromRgb(220, 118, 92), Color.FromRgb(165, 75, 55)),
            OffsetX = 22,
            OffsetY = 0,
            ZOrder = 0
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_forearm_l",
            Name = "Forearm_L.png",
            BoneId = forearmL.Id,
            ImageBase64 = CreateRoundedPartPng(46, 16, Color.FromRgb(245, 200, 165), Color.FromRgb(185, 140, 110)),
            OffsetX = 18,
            OffsetY = 0,
            ZOrder = 0
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_torso",
            Name = "Torso.png",
            BoneId = torso.Id,
            ImageBase64 = CreateRoundedPartPng(74, 48, Color.FromRgb(74, 144, 226), Color.FromRgb(46, 98, 168)),
            OffsetX = 34,
            OffsetY = 0,
            ZOrder = 3
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_head",
            Name = "Head.png",
            BoneId = head.Id,
            ImageBase64 = CreateHeadPng(54, 54),
            OffsetX = 22,
            OffsetY = 0,
            ZOrder = 4
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_arm_r",
            Name = "Arm_R.png",
            BoneId = armR.Id,
            ImageBase64 = CreateRoundedPartPng(52, 18, Color.FromRgb(232, 130, 102), Color.FromRgb(175, 82, 60)),
            OffsetX = 22,
            OffsetY = 0,
            ZOrder = 5
        });
        project.Sprites.Add(new SpriteAttachment
        {
            Id = "spr_forearm_r",
            Name = "Forearm_R.png",
            BoneId = forearmR.Id,
            ImageBase64 = CreateRoundedPartPng(46, 16, Color.FromRgb(245, 200, 165), Color.FromRgb(185, 140, 110)),
            OffsetX = 18,
            OffsetY = 0,
            ZOrder = 6
        });

        // Demo "Wave" Animation Clip
        var waveClip = new AnimationClip
        {
            Name = "Wave",
            Duration = 1.2,
            Fps = 24,
            Loop = true
        };

        // Subtle torso breathing
        var torsoTrack = waveClip.GetOrCreateTrack(torso.Id);
        torsoTrack.Keyframes.Add(new BoneKeyframe { Time = 0.0, X = torso.X, Y = torso.Y, Rotation = -3, Easing = EasingType.EaseInOut });
        torsoTrack.Keyframes.Add(new BoneKeyframe { Time = 0.6, X = torso.X, Y = torso.Y, Rotation = 4, Easing = EasingType.EaseInOut });
        torsoTrack.Keyframes.Add(new BoneKeyframe { Time = 1.2, X = torso.X, Y = torso.Y, Rotation = -3, Easing = EasingType.EaseInOut });

        // Head bob
        var headTrack = waveClip.GetOrCreateTrack(head.Id);
        headTrack.Keyframes.Add(new BoneKeyframe { Time = 0.0, X = head.X, Y = head.Y, Rotation = 4, Easing = EasingType.EaseInOut });
        headTrack.Keyframes.Add(new BoneKeyframe { Time = 0.6, X = head.X, Y = head.Y, Rotation = -6, Easing = EasingType.EaseInOut });
        headTrack.Keyframes.Add(new BoneKeyframe { Time = 1.2, X = head.X, Y = head.Y, Rotation = 4, Easing = EasingType.EaseInOut });

        // Right arm raised & forearm waving
        var armRTrack = waveClip.GetOrCreateTrack(armR.Id);
        armRTrack.Keyframes.Add(new BoneKeyframe { Time = 0.0, X = armR.X, Y = armR.Y, Rotation = -35, Easing = EasingType.EaseInOut });
        armRTrack.Keyframes.Add(new BoneKeyframe { Time = 0.6, X = armR.X, Y = armR.Y, Rotation = -25, Easing = EasingType.EaseInOut });
        armRTrack.Keyframes.Add(new BoneKeyframe { Time = 1.2, X = armR.X, Y = armR.Y, Rotation = -35, Easing = EasingType.EaseInOut });

        var forearmRTrack = waveClip.GetOrCreateTrack(forearmR.Id);
        forearmRTrack.Keyframes.Add(new BoneKeyframe { Time = 0.0, X = forearmR.X, Y = forearmR.Y, Rotation = -35, Easing = EasingType.EaseInOut });
        forearmRTrack.Keyframes.Add(new BoneKeyframe { Time = 0.3, X = forearmR.X, Y = forearmR.Y, Rotation = 20, Easing = EasingType.EaseInOut });
        forearmRTrack.Keyframes.Add(new BoneKeyframe { Time = 0.6, X = forearmR.X, Y = forearmR.Y, Rotation = -35, Easing = EasingType.EaseInOut });
        forearmRTrack.Keyframes.Add(new BoneKeyframe { Time = 0.9, X = forearmR.X, Y = forearmR.Y, Rotation = 20, Easing = EasingType.EaseInOut });
        forearmRTrack.Keyframes.Add(new BoneKeyframe { Time = 1.2, X = forearmR.X, Y = forearmR.Y, Rotation = -35, Easing = EasingType.EaseInOut });

        project.Animations.Add(waveClip);
        project.ExportSettings = new ExportSettings
        {
            FrameWidth = 256,
            FrameHeight = 256,
            ExportFps = 12,
            Layout = SpritesheetLayout.Grid,
            GridColumns = 4,
            Padding = 4,
            FitMode = ExportFitMode.ClipToFrame
        };

        return project;
    }

    private static string CreateRoundedPartPng(int width, int height, Color fill, Color stroke)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var brush = new SolidColorBrush(fill);
            var pen = new Pen(new SolidColorBrush(stroke), 2.5);
            double radius = Math.Min(width, height) * 0.38;
            dc.DrawRoundedRectangle(brush, pen, new Rect(2, 2, width - 4, height - 4), radius, radius);

            // Subtle highlight
            var highlight = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));
            dc.DrawRoundedRectangle(highlight, null, new Rect(6, 5, width - 12, Math.Max(4, (height - 10) * 0.35)), radius * 0.5, radius * 0.5);
        }

        return RenderVisualToBase64Png(visual, width, height);
    }

    private static string CreateHeadPng(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var skin = new SolidColorBrush(Color.FromRgb(246, 206, 172));
            var outline = new Pen(new SolidColorBrush(Color.FromRgb(165, 118, 86)), 2.5);
            dc.DrawEllipse(skin, outline, new Point(width / 2.0, height / 2.0), width / 2.0 - 3, height / 2.0 - 3);

            // Eyes (rotated along bone +X pointing up)
            var eyeBrush = new SolidColorBrush(Color.FromRgb(35, 40, 50));
            dc.DrawEllipse(eyeBrush, null, new Point(width * 0.58, height * 0.36), 3.2, 3.2);
            dc.DrawEllipse(eyeBrush, null, new Point(width * 0.58, height * 0.64), 3.2, 3.2);

            // Smile
            var smilePen = new Pen(eyeBrush, 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(width * 0.38, height * 0.38), false, false);
                ctx.QuadraticBezierTo(new Point(width * 0.28, height * 0.50), new Point(width * 0.38, height * 0.62), true, false);
            }
            dc.DrawGeometry(null, smilePen, geo);
        }

        return RenderVisualToBase64Png(visual, width, height);
    }

    private static string RenderVisualToBase64Png(DrawingVisual visual, int width, int height)
    {
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return Convert.ToBase64String(ms.ToArray());
    }
}
