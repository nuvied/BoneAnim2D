using System.Windows;
using System.Windows.Media;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

public static class SkeletonSolver
{
    /// <summary>
    /// Evaluates the local pose of a bone at the given animation time.
    /// If clip is null or has no keyframes for the bone, returns the bone's rest pose.
    /// </summary>
    public static LocalPose EvaluateLocalPose(Bone bone, AnimationClip? clip, double time, bool isSetupMode)
    {
        if (isSetupMode || clip == null)
        {
            return new LocalPose(bone.X, bone.Y, bone.Rotation, bone.ScaleX, bone.ScaleY);
        }

        var track = clip.FindTrack(bone.Id);
        if (track == null || track.Keyframes.Count == 0)
        {
            return new LocalPose(bone.X, bone.Y, bone.Rotation, bone.ScaleX, bone.ScaleY);
        }

        var keys = track.Keyframes;
        if (keys.Count == 1 || time <= keys[0].Time)
        {
            var k = keys[0];
            return new LocalPose(k.X, k.Y, k.Rotation, k.ScaleX, k.ScaleY);
        }

        if (time >= keys[^1].Time)
        {
            var k = keys[^1];
            return new LocalPose(k.X, k.Y, k.Rotation, k.ScaleX, k.ScaleY);
        }

        // Find surrounding keyframes
        for (int i = 0; i < keys.Count - 1; i++)
        {
            var k0 = keys[i];
            var k1 = keys[i + 1];
            if (time >= k0.Time && time <= k1.Time)
            {
                double span = k1.Time - k0.Time;
                double rawT = span > 1e-6 ? (time - k0.Time) / span : 0.0;
                double t = ApplyEasing(rawT, k0.Easing);

                return new LocalPose(
                    Lerp(k0.X, k1.X, t),
                    Lerp(k0.Y, k1.Y, t),
                    LerpAngle(k0.Rotation, k1.Rotation, t),
                    Lerp(k0.ScaleX, k1.ScaleX, t),
                    Lerp(k0.ScaleY, k1.ScaleY, t));
            }
        }

        var last = keys[^1];
        return new LocalPose(last.X, last.Y, last.Rotation, last.ScaleX, last.ScaleY);
    }

    /// <summary>
    /// Evaluates whether a sprite is visible at time t (stepped keyframe track, falling back to sprite.Visible).
    /// </summary>
    public static bool EvaluateSpriteVisibility(SpriteAttachment sprite, AnimationClip? clip, double time, bool isSetupMode)
    {
        if (isSetupMode || clip == null)
            return sprite.Visible;

        var track = clip.FindSpriteTrack(sprite.Id);
        if (track == null || track.Keyframes.Count == 0)
            return sprite.Visible;

        bool visible = track.Keyframes[0].Visible;
        foreach (var kf in track.Keyframes)
        {
            if (kf.Time <= time + 1e-4)
                visible = kf.Visible;
            else
                break;
        }
        return visible;
    }

    /// <summary>
    /// Evaluates a sprite's animated opacity (0.0..1.0) at time t.
    /// </summary>
    public static double EvaluateSpriteAlpha(SpriteAttachment sprite, AnimationClip? clip, double time, bool isSetupMode)
    {
        double baseAlpha = Math.Clamp(sprite.Alpha, 0.0, 1.0);
        if (isSetupMode || clip == null)
            return baseAlpha;

        var track = clip.FindSpriteTrack(sprite.Id);
        if (track == null || track.Keyframes.Count == 0)
            return baseAlpha;

        var keys = track.Keyframes;
        if (keys.Count == 1 || time <= keys[0].Time)
            return Math.Clamp(keys[0].Alpha, 0.0, 1.0);

        if (time >= keys[^1].Time)
            return Math.Clamp(keys[^1].Alpha, 0.0, 1.0);

        for (int i = 0; i < keys.Count - 1; i++)
        {
            var k0 = keys[i];
            var k1 = keys[i + 1];
            if (time >= k0.Time && time <= k1.Time)
            {
                double span = k1.Time - k0.Time;
                double rawT = span > 1e-6 ? (time - k0.Time) / span : 0.0;
                double t = ApplyEasing(rawT, k0.Easing);
                return Math.Clamp(Lerp(k0.Alpha, k1.Alpha, t), 0.0, 1.0);
            }
        }

        return Math.Clamp(keys[^1].Alpha, 0.0, 1.0);
    }

    /// <summary>
    /// Evaluates a sprite's animated OffsetX, OffsetY, ScaleX, ScaleY at time t.
    /// Falls back to the sprite's base setup values when no keyframe or field is set.
    /// </summary>
    public static (double OffsetX, double OffsetY, double ScaleX, double ScaleY) EvaluateSpriteTransform(
        SpriteAttachment sprite,
        AnimationClip? clip,
        double time,
        bool isSetupMode)
    {
        if (isSetupMode || clip == null)
            return (sprite.OffsetX, sprite.OffsetY, sprite.ScaleX, sprite.ScaleY);

        var track = clip.FindSpriteTrack(sprite.Id);
        if (track == null || track.Keyframes.Count == 0)
            return (sprite.OffsetX, sprite.OffsetY, sprite.ScaleX, sprite.ScaleY);

        var keys = track.Keyframes;
        if (keys.Count == 1 || time <= keys[0].Time)
        {
            var k = keys[0];
            return (k.OffsetX ?? sprite.OffsetX, k.OffsetY ?? sprite.OffsetY, k.ScaleX ?? sprite.ScaleX, k.ScaleY ?? sprite.ScaleY);
        }

        if (time >= keys[^1].Time)
        {
            var k = keys[^1];
            return (k.OffsetX ?? sprite.OffsetX, k.OffsetY ?? sprite.OffsetY, k.ScaleX ?? sprite.ScaleX, k.ScaleY ?? sprite.ScaleY);
        }

        for (int i = 0; i < keys.Count - 1; i++)
        {
            var k0 = keys[i];
            var k1 = keys[i + 1];
            if (time >= k0.Time && time <= k1.Time)
            {
                double span = k1.Time - k0.Time;
                double rawT = span > 1e-6 ? (time - k0.Time) / span : 0.0;
                double t = ApplyEasing(rawT, k0.Easing);

                double ox0 = k0.OffsetX ?? sprite.OffsetX;
                double oy0 = k0.OffsetY ?? sprite.OffsetY;
                double sx0 = k0.ScaleX ?? sprite.ScaleX;
                double sy0 = k0.ScaleY ?? sprite.ScaleY;

                double ox1 = k1.OffsetX ?? sprite.OffsetX;
                double oy1 = k1.OffsetY ?? sprite.OffsetY;
                double sx1 = k1.ScaleX ?? sprite.ScaleX;
                double sy1 = k1.ScaleY ?? sprite.ScaleY;

                return (Lerp(ox0, ox1, t), Lerp(oy0, oy1, t), Lerp(sx0, sx1, t), Lerp(sy0, sy1, t));
            }
        }

        var last = keys[^1];
        return (last.OffsetX ?? sprite.OffsetX, last.OffsetY ?? sprite.OffsetY, last.ScaleX ?? sprite.ScaleX, last.ScaleY ?? sprite.ScaleY);
    }

    /// <summary>
    /// Evaluates an IK constraint's world target and bend direction at time t.
    /// </summary>
    public static (Point Target, bool BendPositive) EvaluateIkTarget(IkConstraint ik, AnimationClip? clip, double time, bool isSetupMode)
    {
        if (isSetupMode || clip == null)
            return (new Point(ik.TargetX, ik.TargetY), ik.BendPositive);

        var track = clip.FindIkTrack(ik.Id);
        if (track == null || track.Keyframes.Count == 0)
            return (new Point(ik.TargetX, ik.TargetY), ik.BendPositive);

        var keys = track.Keyframes;
        if (keys.Count == 1 || time <= keys[0].Time)
            return (new Point(keys[0].TargetX, keys[0].TargetY), keys[0].BendPositive);

        if (time >= keys[^1].Time)
            return (new Point(keys[^1].TargetX, keys[^1].TargetY), keys[^1].BendPositive);

        for (int i = 0; i < keys.Count - 1; i++)
        {
            var k0 = keys[i];
            var k1 = keys[i + 1];
            if (time >= k0.Time && time <= k1.Time)
            {
                double span = k1.Time - k0.Time;
                double rawT = span > 1e-6 ? (time - k0.Time) / span : 0.0;
                double t = ApplyEasing(rawT, k0.Easing);
                return (new Point(Lerp(k0.TargetX, k1.TargetX, t), Lerp(k0.TargetY, k1.TargetY, t)), k0.BendPositive);
            }
        }

        var last = keys[^1];
        return (new Point(last.TargetX, last.TargetY), last.BendPositive);
    }

    /// <summary>
    /// Computes Forward Kinematics + 2-Bone Inverse Kinematics world transforms for all bones in the project.
    /// </summary>
    public static Dictionary<string, WorldBoneTransform> Solve(
        ProjectData project,
        AnimationClip? clip,
        double time,
        bool isSetupMode)
    {
        var result = new Dictionary<string, WorldBoneTransform>(project.Bones.Count);
        var boneMap = project.Bones.ToDictionary(b => b.Id);
        var localPoses = new Dictionary<string, LocalPose>(project.Bones.Count);
        var maintainedWorldRotations = new Dictionary<string, double>();
        var visiting = new HashSet<string>();

        foreach (var b in project.Bones)
            localPoses[b.Id] = EvaluateLocalPose(b, clip, time, isSetupMode);

        WorldBoneTransform ResolveBone(Bone bone)
        {
            if (result.TryGetValue(bone.Id, out var existing))
                return existing;

            Matrix parentWorld = Matrix.Identity;
            double parentWorldRot = 0.0;

            if (!string.IsNullOrEmpty(bone.ParentId)
                && boneMap.TryGetValue(bone.ParentId, out var parentBone)
                && visiting.Add(bone.Id))
            {
                var parentTf = ResolveBone(parentBone);
                parentWorld = parentTf.WorldMatrix;
                parentWorldRot = parentTf.WorldRotation;
                visiting.Remove(bone.Id);
            }

            var local = localPoses[bone.Id];
            double effectiveRot = maintainedWorldRotations.TryGetValue(bone.Id, out double fixedWorldRot)
                ? fixedWorldRot - parentWorldRot
                : local.Rotation;

            var localMatrix = Matrix.Identity;
            localMatrix.Scale(local.ScaleX, local.ScaleY);
            localMatrix.Rotate(effectiveRot);
            localMatrix.Translate(local.X, local.Y);

            var worldMatrix = Matrix.Multiply(localMatrix, parentWorld);
            var origin = worldMatrix.Transform(new Point(0, 0));
            var tip = worldMatrix.Transform(new Point(bone.Length, 0));

            var tf = new WorldBoneTransform
            {
                BoneId = bone.Id,
                Local = local,
                WorldMatrix = worldMatrix,
                ParentWorldMatrix = parentWorld,
                WorldOrigin = origin,
                WorldTip = tip,
                WorldRotation = parentWorldRot + effectiveRot
            };

            result[bone.Id] = tf;
            return tf;
        }

        foreach (var bone in project.Bones)
            ResolveBone(bone);

        // Apply 2-Bone IK constraints (active in Animate Mode)
        if (!isSetupMode && project.IkConstraints.Count > 0)
        {
            foreach (var ik in project.IkConstraints)
            {
                if (!ik.Enabled) continue;
                if (!boneMap.TryGetValue(ik.UpperBoneId, out var upperBone)) continue;
                if (!boneMap.TryGetValue(ik.LowerBoneId, out var lowerBone)) continue;
                if (!result.TryGetValue(upperBone.Id, out var upperTf)) continue;
                if (!result.TryGetValue(lowerBone.Id, out var lowerTf)) continue;

                // Preserve world orientation of bones directly below the IK lower bone
                double preIkLowerWorldRot = lowerTf.WorldRotation;
                foreach (var child in project.Bones)
                {
                    if (child.ParentId == lowerBone.Id && !maintainedWorldRotations.ContainsKey(child.Id))
                    {
                        maintainedWorldRotations[child.Id] = preIkLowerWorldRot + localPoses[child.Id].Rotation;
                    }
                }

                var (target, bendPositive) = EvaluateIkTarget(ik, clip, time, isSetupMode);

                // Lengths in world space
                double len1 = (lowerTf.WorldOrigin - upperTf.WorldOrigin).Length;
                double len2 = (lowerTf.WorldTip - lowerTf.WorldOrigin).Length;
                if (len1 < 1e-3 || len2 < 1e-3) continue;

                var toTarget = target - upperTf.WorldOrigin;
                double dist = Math.Clamp(toTarget.Length, Math.Abs(len1 - len2) + 0.001, len1 + len2 - 0.001);
                double targetAngle = Math.Atan2(toTarget.Y, toTarget.X);

                // Law of cosines
                double cosA = Math.Clamp((len1 * len1 + dist * dist - len2 * len2) / (2.0 * len1 * dist), -1.0, 1.0);
                double angleA = Math.Acos(cosA);

                double cosB = Math.Clamp((len1 * len1 + len2 * len2 - dist * dist) / (2.0 * len1 * len2), -1.0, 1.0);
                double angleB = Math.Acos(cosB);

                double sign = bendPositive ? 1.0 : -1.0;
                double desiredUpperWorldRad = targetAngle - sign * angleA;
                double desiredLowerWorldRad = desiredUpperWorldRad + sign * (Math.PI - angleB);

                // Account for child bone's offset angle relative to upper bone +X axis
                double parentWorldRotDeg = 0.0;
                if (!string.IsNullOrEmpty(upperBone.ParentId) && result.TryGetValue(upperBone.ParentId, out var upParentTf))
                    parentWorldRotDeg = upParentTf.WorldRotation;

                double upperWorldDeg = desiredUpperWorldRad * 180.0 / Math.PI;
                double lowerWorldDeg = desiredLowerWorldRad * 180.0 / Math.PI;

                var upLocal = localPoses[upperBone.Id];
                upLocal.Rotation = upperWorldDeg - parentWorldRotDeg;
                localPoses[upperBone.Id] = upLocal;

                var loLocal = localPoses[lowerBone.Id];
                loLocal.Rotation = lowerWorldDeg - upperWorldDeg;
                localPoses[lowerBone.Id] = loLocal;

                // Recompute world transforms with updated IK rotations
                result.Clear();
                visiting.Clear();
                foreach (var bone in project.Bones)
                    ResolveBone(bone);
            }
        }

        return result;
    }

    /// <summary>
    /// Checks if candidateParentId is a descendant of boneId (prevents hierarchy cycles).
    /// </summary>
    public static bool WouldCreateCycle(ProjectData project, string boneId, string? candidateParentId)
    {
        if (string.IsNullOrEmpty(candidateParentId)) return false;
        if (candidateParentId == boneId) return true;

        var map = project.Bones.ToDictionary(b => b.Id);
        var current = candidateParentId;
        var visited = new HashSet<string>();

        while (!string.IsNullOrEmpty(current) && map.TryGetValue(current, out var b))
        {
            if (!visited.Add(current)) return true;
            if (b.ParentId == boneId) return true;
            current = b.ParentId;
        }

        return false;
    }

    public static double ApplyEasing(double t, EasingType easing)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return easing switch
        {
            EasingType.Step => 0.0,
            EasingType.EaseIn => t * t,
            EasingType.EaseOut => 1.0 - (1.0 - t) * (1.0 - t),
            EasingType.EaseInOut => t < 0.5 ? 2.0 * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 2) / 2.0,
            _ => t
        };
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static double LerpAngle(double a, double b, double t)
    {
        double diff = ((b - a + 540.0) % 360.0) - 180.0;
        return a + diff * t;
    }
}
