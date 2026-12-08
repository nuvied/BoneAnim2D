using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

public static class ProjectSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Dictionary<string, BitmapImage> ImageCache = new();

    public static void Save(ProjectData project, string filePath)
    {
        // Keep keyframes sorted by time before saving
        foreach (var clip in project.Animations)
        {
            foreach (var track in clip.Tracks)
            {
                track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
            }
        }

        string json = JsonSerializer.Serialize(project, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static ProjectData Load(string filePath)
    {
        string json = File.ReadAllText(filePath);
        var project = JsonSerializer.Deserialize<ProjectData>(json, JsonOptions)
            ?? throw new InvalidDataException("Invalid project file.");

        project.Bones ??= new();
        project.Sprites ??= new();
        project.IkConstraints ??= new();
        project.Animations ??= new();
        project.ExportSettings ??= new();
        project.ExportSettings.PixelArt ??= new();

        foreach (var spr in project.Sprites)
        {
            spr.Bindings ??= new();
            spr.PaintedWeights ??= new();
        }

        foreach (var clip in project.Animations)
        {
            clip.Tracks ??= new();
            clip.IkTracks ??= new();
            clip.SpriteTracks ??= new();
            foreach (var track in clip.Tracks)
                track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
            foreach (var track in clip.IkTracks)
                track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
            foreach (var track in clip.SpriteTracks)
                track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
        }

        ClearImageCache();
        return project;
    }

    public static string EncodeImageFileToBase64(string imagePath)
    {
        byte[] bytes = File.ReadAllBytes(imagePath);
        return Convert.ToBase64String(bytes);
    }

    public static BitmapImage? GetSpriteImage(SpriteAttachment sprite)
    {
        if (string.IsNullOrEmpty(sprite.ImageBase64))
            return null;

        if (ImageCache.TryGetValue(sprite.Id, out var cached))
            return cached;

        try
        {
            byte[] bytes = Convert.FromBase64String(sprite.ImageBase64);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            ImageCache[sprite.Id] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static void InvalidateSpriteCache(string spriteId)
    {
        ImageCache.Remove(spriteId);
        CrispSpriteRasterizer.Invalidate(spriteId);
        MeshDeformer.InvalidatePixelCache(spriteId);
    }

    public static void ClearImageCache()
    {
        ImageCache.Clear();
        CrispSpriteRasterizer.ClearCache();
        MeshDeformer.ClearPixelCache();
    }
}
