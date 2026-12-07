using System.Text.Json;
using System.Text.Json.Serialization;
using BoneAnim2D.Models;

namespace BoneAnim2D.Engine;

/// <summary>
/// Fast snapshot-based Undo/Redo manager. Pools SpriteAttachment ImageBase64 blobs in memory
/// so snapshots only serialize lightweight skeleton/sprite-metadata/keyframe JSON.
/// </summary>
public class UndoManager
{
    private const int MaxHistory = 100;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly Stack<string> _undoStack = new();
    private readonly Stack<string> _redoStack = new();
    private readonly Dictionary<string, string> _imagePool = new();

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _imagePool.Clear();
    }

    /// <summary>
    /// Captures the current project state onto the Undo stack and clears Redo.
    /// </summary>
    public void RecordState(ProjectData project)
    {
        string snap = CaptureSnapshot(project);
        if (_undoStack.Count > 0 && _undoStack.Peek() == snap)
            return;

        _undoStack.Push(snap);
        _redoStack.Clear();

        if (_undoStack.Count > MaxHistory)
        {
            // Trim oldest entries
            var items = _undoStack.ToArray(); // top-first
            _undoStack.Clear();
            for (int i = Math.Min(items.Length, MaxHistory) - 1; i >= 0; i--)
                _undoStack.Push(items[i]);
        }
    }

    public ProjectData? Undo(ProjectData currentProject)
    {
        if (!CanUndo) return null;
        _redoStack.Push(CaptureSnapshot(currentProject));
        string prev = _undoStack.Pop();
        return RestoreSnapshot(prev);
    }

    public ProjectData? Redo(ProjectData currentProject)
    {
        if (!CanRedo) return null;
        _undoStack.Push(CaptureSnapshot(currentProject));
        string next = _redoStack.Pop();
        return RestoreSnapshot(next);
    }

    private string CaptureSnapshot(ProjectData project)
    {
        // Temporarily swap out ImageBase64 into pool so serialization is tiny and fast
        var savedImages = new List<(SpriteAttachment sprite, string b64)>(project.Sprites.Count);
        foreach (var spr in project.Sprites)
        {
            if (!string.IsNullOrEmpty(spr.ImageBase64))
            {
                _imagePool[spr.Id] = spr.ImageBase64;
                savedImages.Add((spr, spr.ImageBase64));
                spr.ImageBase64 = string.Empty;
            }
        }

        try
        {
            return JsonSerializer.Serialize(project, JsonOptions);
        }
        finally
        {
            foreach (var (spr, b64) in savedImages)
                spr.ImageBase64 = b64;
        }
    }

    private ProjectData RestoreSnapshot(string json)
    {
        var restored = JsonSerializer.Deserialize<ProjectData>(json, JsonOptions)
            ?? new ProjectData();

        foreach (var spr in restored.Sprites)
        {
            if (string.IsNullOrEmpty(spr.ImageBase64) && _imagePool.TryGetValue(spr.Id, out var b64))
            {
                spr.ImageBase64 = b64;
            }
        }

        return restored;
    }
}
