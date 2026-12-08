using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using BoneAnim2D.Dialogs;
using BoneAnim2D.Engine;
using BoneAnim2D.Models;

namespace BoneAnim2D;

public partial class MainWindow : Window
{
    private ProjectData _project = null!;
    private AnimationClip? _activeClip;
    private string? _selectedBoneId;
    private string? _selectedSpriteId;
    private string? _selectedBindingBoneId;
    private BoneKeyframe? _selectedKeyframe;
    private string? _currentFilePath;

    private bool _isSetupMode = false;
    private bool _isPlaying = false;
    private double _currentTime = 0.0;
    private double _playbackSpeed = 1.0;
    private bool _suppressUiEvents = true;

    private record CopiedKey(string BoneId, double RelativeTime, BoneKeyframe Key);
    private List<CopiedKey> _keyframeClipboard = new();
    private Dictionary<string, LocalPose> _poseClipboard = new();
    private string? _selectedIkId;
    private PreviewWindow? _previewWindow;

    private readonly UndoManager _undoManager = new();
    private readonly DispatcherTimer _playTimer;
    private readonly Stopwatch _playStopwatch = new();
    private double _lastTickSeconds;

    private record BoneListItem(Bone Bone, string DisplayName)
    {
        public string EyeLabel => Bone.Visible ? "👁" : "—";
        public double NameOpacity => Bone.Visible ? 1.0 : 0.45;
    }
    private record BindingListItem(SpriteBoneBinding Binding, string DisplayName);
    private record BoneOption(string? BoneId, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    public MainWindow()
    {
        InitializeComponent();

        EasingCombo.ItemsSource = Enum.GetValues<EasingType>();
        EasingCombo.SelectedItem = EasingType.Linear;

        // Wire Viewport events
        Viewport.BoneSelected += OnViewportBoneSelected;
        Viewport.PoseDragStarted += () => RecordUndo();
        Viewport.BonePoseChanged += OnViewportBonePoseChanged;
        Viewport.IkSelected += id => { _selectedIkId = id; Viewport.SelectedIkId = id; };
        Viewport.IkTargetChanged += OnViewportIkTargetChanged;
        Viewport.SpriteTransformChanged += (spr, offX, offY, isOffsetDrag) =>
        {
            if (isOffsetDrag && !_isSetupMode && _activeClip != null && AutoKeyBtn.IsChecked == true)
            {
                var (_, _, sx, sy) = SkeletonSolver.EvaluateSpriteTransform(spr, _activeClip, _currentTime, isSetupMode: false);
                bool vis = SkeletonSolver.EvaluateSpriteVisibility(spr, _activeClip, _currentTime, isSetupMode: false);
                double alpha = SkeletonSolver.EvaluateSpriteAlpha(spr, _activeClip, _currentTime, isSetupMode: false);
                UpsertSpriteKeyframe(spr, _currentTime, vis, alpha, offX, offY, sx, sy);
            }
            else
            {
                spr.OffsetX = offX;
                spr.OffsetY = offY;
            }
            _suppressUiEvents = true;
            RefreshSpriteInspector();
            _suppressUiEvents = false;
        };
        Viewport.WeightPaintStarted += () => RecordUndo();
        Viewport.WeightsChanged += () => Viewport.Refresh();

        // Wire Timeline events
        Timeline.TimeScrubbed += OnTimelineTimeScrubbed;
        Timeline.BoneSelected += OnViewportBoneSelected;
        Timeline.KeyframeSelectionChanged += OnTimelineKeyframeSelected;
        Timeline.KeyframeDragStarted += () => RecordUndo();
        Timeline.KeyframesModified += () => Viewport.Refresh();

        // 60fps playback timer
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _playTimer.Tick += PlayTimer_Tick;

        // Load demo rig on startup so user can test immediately
        LoadProject(SampleProjectFactory.CreateDemoRig(), null);
    }

    private void LoadProject(ProjectData project, string? filePath)
    {
        StopPlayback();
        _undoManager.Clear();
        MeshDeformer.ClearPixelCache();
        _project = project;
        _currentFilePath = filePath;
        _activeClip = _project.Animations.FirstOrDefault();
        if (_activeClip == null)
        {
            _activeClip = new AnimationClip { Name = "Idle", Duration = 1.0, Fps = 24, Loop = true };
            _project.Animations.Add(_activeClip);
        }

        _selectedBoneId = _project.Bones.FirstOrDefault()?.Id;
        SyncSpriteSelectionToBone(_selectedBoneId, fallbackToFirst: true);
        _selectedKeyframe = null;
        Timeline.ClearKeySelection();
        _currentTime = 0.0;

        Viewport.Project = _project;
        Timeline.Project = _project;
        Viewport.ResetCamera();

        UpdateWindowTitle();
        RefreshAllUi();
    }

    private void SyncSpriteSelectionToBone(string? boneId, bool fallbackToFirst = false)
    {
        if (!string.IsNullOrEmpty(boneId))
        {
            var attached = _project.Sprites.FirstOrDefault(s => s.BoneId == boneId);
            if (attached != null)
            {
                _selectedSpriteId = attached.Id;
                return;
            }
        }

        _selectedSpriteId = fallbackToFirst ? _project.Sprites.FirstOrDefault()?.Id : null;
    }

    private void SelectBone(string? boneId)
    {
        _selectedBoneId = boneId;
        _selectedKeyframe = null;
        SyncSpriteSelectionToBone(boneId);
        RefreshAllUi();
    }

    private void RecordUndo()
    {
        if (_project == null) return;
        _undoManager.RecordState(_project);
        UpdateUndoRedoButtons();
    }

    private void ApplyRestoredProject(ProjectData restored)
    {
        StopPlayback();
        string? prevClipId = _activeClip?.Id;

        _project = restored;
        _activeClip = _project.Animations.FirstOrDefault(c => c.Id == prevClipId)
                      ?? _project.Animations.FirstOrDefault();
        if (_activeClip == null)
        {
            _activeClip = new AnimationClip { Name = "Idle", Duration = 1.0, Fps = 24, Loop = true };
            _project.Animations.Add(_activeClip);
        }

        if (_selectedBoneId != null && !_project.Bones.Any(b => b.Id == _selectedBoneId))
            _selectedBoneId = _project.Bones.FirstOrDefault()?.Id;

        if (_selectedSpriteId != null && !_project.Sprites.Any(s => s.Id == _selectedSpriteId))
            SyncSpriteSelectionToBone(_selectedBoneId);

        _selectedKeyframe = null;
        Timeline.ClearKeySelection();
        _currentTime = Math.Clamp(_currentTime, 0.0, _activeClip.Duration);

        Viewport.Project = _project;
        Timeline.Project = _project;
        RefreshAllUi();
    }

    private void UpdateUndoRedoButtons()
    {
        if (UndoBtn != null) UndoBtn.IsEnabled = _undoManager.CanUndo;
        if (RedoBtn != null) RedoBtn.IsEnabled = _undoManager.CanRedo;
        if (UndoMenuItem != null) UndoMenuItem.IsEnabled = _undoManager.CanUndo;
        if (RedoMenuItem != null) RedoMenuItem.IsEnabled = _undoManager.CanRedo;
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        var prev = _undoManager.Undo(_project);
        if (prev != null)
            ApplyRestoredProject(prev);
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        var next = _undoManager.Redo(_project);
        if (next != null)
            ApplyRestoredProject(next);
    }

    private void UpdateWindowTitle()
    {
        string fileLabel = string.IsNullOrEmpty(_currentFilePath) ? _project.Name : Path.GetFileName(_currentFilePath);
        Title = $"BoneAnim2D — {fileLabel}";
    }

    private void RefreshAllUi()
    {
        _suppressUiEvents = true;

        // Sync viewport & timeline state
        Viewport.ActiveClip = _activeClip;
        Viewport.CurrentTime = _currentTime;
        Viewport.IsSetupMode = _isSetupMode;
        Viewport.SelectedBoneId = _selectedBoneId;
        Viewport.SelectedSpriteId = _selectedSpriteId;

        Timeline.ActiveClip = _activeClip;
        Timeline.CurrentTime = _currentTime;
        Timeline.SelectedBoneId = _selectedBoneId;

        SetupModeBtn.IsChecked = _isSetupMode;
        AnimateModeBtn.IsChecked = !_isSetupMode;
        TextureFilterCheck.IsChecked = _project.ExportSettings.TextureFiltering;
        Viewport.TextureFiltering = _project.ExportSettings.TextureFiltering;
        PixelFxScaleSpinner.SetValueSilent(_project.ExportSettings.PixelArt.PixelScale);
        PixelFxScaleSpinner.IsEnabled = LivePixelFxCheck.IsChecked == true;

        RefreshBoneList();
        RefreshSpriteList();
        RefreshClipControls();
        RefreshBoneInspector();
        RefreshSpriteInspector();
        UpdateTimeReadout();
        UpdateUndoRedoButtons();

        _suppressUiEvents = false;

        Viewport.Refresh();
        Timeline.Refresh();
        _previewWindow?.UpdateProjectContext(_project, _activeClip, _currentTime);
    }

    private void RefreshBoneList()
    {
        var items = new List<BoneListItem>();
        var childrenLookup = _project.Bones.ToLookup(b => b.ParentId ?? string.Empty);

        void AddRecursive(string parentKey, int depth)
        {
            foreach (var bone in childrenLookup[parentKey])
            {
                string indent = new string(' ', depth * 3);
                string prefix = depth > 0 ? "└ " : "• ";
                items.Add(new BoneListItem(bone, $"{indent}{prefix}{bone.Name}"));
                AddRecursive(bone.Id, depth + 1);
            }
        }

        AddRecursive(string.Empty, 0);

        var addedIds = items.Select(i => i.Bone.Id).ToHashSet();
        foreach (var b in _project.Bones)
        {
            if (!addedIds.Contains(b.Id))
                items.Add(new BoneListItem(b, $"• {b.Name}"));
        }

        BoneListBox.ItemsSource = items;
        BoneListBox.SelectedItem = items.FirstOrDefault(i => i.Bone.Id == _selectedBoneId);
    }

    private void RefreshSpriteList()
    {
        var ordered = _project.Sprites.OrderByDescending(s => s.ZOrder).ToList();
        SpriteListBox.ItemsSource = ordered;
        SpriteListBox.SelectedItem = ordered.FirstOrDefault(s => s.Id == _selectedSpriteId);
    }

    private void RefreshClipControls()
    {
        ClipCombo.ItemsSource = null;
        ClipCombo.ItemsSource = _project.Animations;
        ClipCombo.SelectedItem = _activeClip;

        PlaybackSpeedSpinner.SetValueSilent(_playbackSpeed);

        if (_activeClip != null)
        {
            int totalFrames = _activeClip.TotalFrames;
            ClipFramesSpinner.SetValueSilent(totalFrames);
            ClipFpsSpinner.SetValueSilent(_activeClip.Fps);
            ClipLoopCheck.IsChecked = _activeClip.Loop;
            LoopRangeCheck.IsChecked = _activeClip.UseLoopRange;

            if (_activeClip.LoopEndFrame <= _activeClip.LoopStartFrame || _activeClip.LoopEndFrame > totalFrames)
                _activeClip.LoopEndFrame = totalFrames;
            _activeClip.LoopStartFrame = Math.Clamp(_activeClip.LoopStartFrame, 0, Math.Max(0, totalFrames - 1));

            LoopStartSpinner.Maximum = Math.Max(0, totalFrames - 1);
            LoopEndSpinner.Maximum = totalFrames;
            LoopStartSpinner.SetValueSilent(_activeClip.LoopStartFrame);
            LoopEndSpinner.SetValueSilent(_activeClip.LoopEndFrame);
            LoopStartSpinner.IsEnabled = _activeClip.UseLoopRange;
            LoopEndSpinner.IsEnabled = _activeClip.UseLoopRange;
        }
    }

    private void RefreshBoneInspector()
    {
        var bone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        BoneInspectorPanel.IsEnabled = bone != null;

        var parentOptions = new List<BoneOption> { new(null, "(None — Root)") };
        foreach (var b in _project.Bones)
        {
            if (bone == null || b.Id != bone.Id)
                parentOptions.Add(new BoneOption(b.Id, b.Name));
        }
        BoneParentCombo.ItemsSource = parentOptions;

        if (bone == null)
        {
            BoneNameBox.Text = string.Empty;
            BoneXSpinner.SetValueSilent(0);
            BoneYSpinner.SetValueSilent(0);
            BoneRotSpinner.SetValueSilent(0);
            BoneLenSpinner.SetValueSilent(0);
            BoneScaleXSpinner.SetValueSilent(1);
            BoneScaleYSpinner.SetValueSilent(1);
            return;
        }

        var pose = SkeletonSolver.EvaluateLocalPose(bone, _activeClip, _currentTime, _isSetupMode);

        BoneNameBox.Text = bone.Name;
        BoneVisibleCheck.IsChecked = bone.Visible;
        BoneParentCombo.SelectedItem = parentOptions.FirstOrDefault(o => o.BoneId == bone.ParentId) ?? parentOptions[0];
        BoneXSpinner.SetValueSilent(pose.X);
        BoneYSpinner.SetValueSilent(pose.Y);
        BoneRotSpinner.SetValueSilent(pose.Rotation);
        BoneLenSpinner.SetValueSilent(bone.Length);
        BoneScaleXSpinner.SetValueSilent(pose.ScaleX);
        BoneScaleYSpinner.SetValueSilent(pose.ScaleY);
        BoneLenSpinner.IsEnabled = _isSetupMode;
    }

    private void RefreshSpriteInspector()
    {
        var sprite = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        SpriteInspectorPanel.IsEnabled = sprite != null;

        var boneOptions = new List<BoneOption> { new(null, "(Unattached)") };
        foreach (var b in _project.Bones)
            boneOptions.Add(new BoneOption(b.Id, b.Name));
        SpriteBoneCombo.ItemsSource = boneOptions;

        if (sprite == null)
        {
            SpriteNameBox.Text = string.Empty;
            SpriteBoneCombo.SelectedItem = boneOptions[0];
            SpriteOffXSpinner.SetValueSilent(0);
            SpriteOffYSpinner.SetValueSilent(0);
            SpriteRotSpinner.SetValueSilent(0);
            SpriteZSpinner.SetValueSilent(0);
            SpriteScaleXSpinner.SetValueSilent(1);
            SpriteScaleYSpinner.SetValueSilent(1);
            SpritePivotXSpinner.SetValueSilent(0.5);
            SpritePivotYSpinner.SetValueSilent(0.5);
            SpriteAlphaSpinner.SetValueSilent(1.0);
            SpriteVisibleCheck.IsChecked = false;
            return;
        }

        var (offX, offY, scaleX, scaleY) = SkeletonSolver.EvaluateSpriteTransform(sprite, _activeClip, _currentTime, _isSetupMode);
        SpriteNameBox.Text = sprite.Name;
        SpriteBoneCombo.SelectedItem = boneOptions.FirstOrDefault(o => o.BoneId == sprite.BoneId) ?? boneOptions[0];
        SpriteOffXSpinner.SetValueSilent(offX);
        SpriteOffYSpinner.SetValueSilent(offY);
        SpriteRotSpinner.SetValueSilent(sprite.Rotation);
        SpriteZSpinner.SetValueSilent(sprite.ZOrder);
        SpriteScaleXSpinner.SetValueSilent(scaleX);
        SpriteScaleYSpinner.SetValueSilent(scaleY);
        SpritePivotXSpinner.SetValueSilent(sprite.PivotX);
        SpritePivotYSpinner.SetValueSilent(sprite.PivotY);
        SpriteAlphaSpinner.SetValueSilent(SkeletonSolver.EvaluateSpriteAlpha(sprite, _activeClip, _currentTime, _isSetupMode));
        SpriteVisibleCheck.IsChecked = SkeletonSolver.EvaluateSpriteVisibility(sprite, _activeClip, _currentTime, _isSetupMode);

        // Mesh Deformation & Skin Weights
        SpriteMeshDeformCheck.IsChecked = sprite.UseMeshDeform;
        MeshDeformPanel.IsEnabled = sprite.UseMeshDeform;
        MeshColsSpinner.SetValueSilent(sprite.MeshCols);
        MeshRowsSpinner.SetValueSilent(sprite.MeshRows);
        SpriteSquashCheck.IsChecked = sprite.PreserveVolumeSquash;
        SquashStrengthSpinner.SetValueSilent(sprite.SquashStrength);
        SquashStrengthSpinner.IsEnabled = sprite.PreserveVolumeSquash;
        WeightFalloffSpinner.SetValueSilent(sprite.WeightFalloff);

        var bindingItems = new List<BindingListItem>();
        foreach (var b in sprite.Bindings)
        {
            string bName = _project.Bones.FirstOrDefault(x => x.Id == b.BoneId)?.Name ?? b.BoneId;
            bindingItems.Add(new BindingListItem(b, $"{bName}  (R: {b.InfluenceRadius:0})"));
        }
        BoundBonesListBox.ItemsSource = bindingItems;

        var activeBindingItem = bindingItems.FirstOrDefault(i => i.Binding.BoneId == _selectedBindingBoneId)
                                ?? bindingItems.FirstOrDefault(i => i.Binding.BoneId == _selectedBoneId)
                                ?? bindingItems.FirstOrDefault();
        BoundBonesListBox.SelectedItem = activeBindingItem;
        _selectedBindingBoneId = activeBindingItem?.Binding.BoneId;
        Viewport.ActiveWeightBoneId = _selectedBindingBoneId;

        BindingPropsPanel.IsEnabled = activeBindingItem != null;
        if (activeBindingItem != null)
        {
            WeightRadiusSpinner.SetValueSilent(activeBindingItem.Binding.InfluenceRadius);
            WeightMultSpinner.SetValueSilent(activeBindingItem.Binding.WeightMultiplier);
        }
        else
        {
            WeightRadiusSpinner.SetValueSilent(65);
            WeightMultSpinner.SetValueSilent(1.0);
        }

        if (!sprite.UseMeshDeform && Viewport.IsWeightPaintMode)
        {
            Viewport.IsWeightPaintMode = false;
            WeightPaintModeBtn.IsChecked = false;
        }
        BrushRadiusSpinner.SetValueSilent(Viewport.WeightBrushRadius);
        BrushStrengthSpinner.SetValueSilent(Viewport.WeightBrushStrength);
        WeightBrushPanel.IsEnabled = Viewport.IsWeightPaintMode;
    }

    private void UpdateTimeReadout()
    {
        int fps = _activeClip?.Fps ?? 24;
        int totalFrames = _activeClip?.TotalFrames ?? 24;
        int frame = (int)Math.Round(_currentTime * fps);
        TimeReadoutText.Text = $"{frame}f / {totalFrames}f ({_currentTime:0.00}s)";
    }

    // --- Viewport & Timeline Callbacks ---

    private void OnViewportBoneSelected(string? boneId)
    {
        SelectBone(boneId);
    }

    private void OnViewportBonePoseChanged(Bone bone, LocalPose newPose, double? newLength)
    {
        if (_isSetupMode)
        {
            bone.X = newPose.X;
            bone.Y = newPose.Y;
            bone.Rotation = newPose.Rotation;
            bone.ScaleX = newPose.ScaleX;
            bone.ScaleY = newPose.ScaleY;
            if (newLength.HasValue) bone.Length = newLength.Value;
        }
        else if (_activeClip != null)
        {
            UpsertKeyframe(bone.Id, _currentTime, newPose);
        }

        _suppressUiEvents = true;
        RefreshBoneInspector();
        _suppressUiEvents = false;
        Timeline.Refresh();
    }

    private void OnTimelineTimeScrubbed(double time)
    {
        StopPlayback();
        _currentTime = time;
        Viewport.CurrentTime = _currentTime;
        Timeline.CurrentTime = _currentTime;
        UpdateTimeReadout();

        _suppressUiEvents = true;
        RefreshBoneInspector();
        RefreshSpriteInspector();
        _suppressUiEvents = false;
        Viewport.Refresh();
        _previewWindow?.UpdateProjectContext(_project, _activeClip, _currentTime);
    }

    private void OnTimelineKeyframeSelected(string? boneId, BoneKeyframe? kf)
    {
        if (!string.IsNullOrEmpty(boneId))
        {
            _selectedBoneId = boneId;
            SyncSpriteSelectionToBone(boneId);
        }
        _selectedKeyframe = kf;

        _suppressUiEvents = true;
        if (kf != null)
            EasingCombo.SelectedItem = kf.Easing;
        Viewport.SelectedBoneId = _selectedBoneId;
        Viewport.SelectedSpriteId = _selectedSpriteId;
        RefreshBoneList();
        RefreshSpriteList();
        RefreshBoneInspector();
        RefreshSpriteInspector();
        _suppressUiEvents = false;
        Viewport.Refresh();
    }

    // --- Keyframe Helpers ---

    private BoneKeyframe? FindKeyframeAtTime(string boneId, double time)
    {
        var track = _activeClip?.FindTrack(boneId);
        return track?.Keyframes.FirstOrDefault(k => Math.Abs(k.Time - time) < 0.005);
    }

    private BoneKeyframe UpsertKeyframe(string boneId, double time, LocalPose pose)
    {
        var track = _activeClip!.GetOrCreateTrack(boneId);
        var existing = track.Keyframes.FirstOrDefault(k => Math.Abs(k.Time - time) < 0.005);
        if (existing != null)
        {
            existing.X = pose.X;
            existing.Y = pose.Y;
            existing.Rotation = pose.Rotation;
            existing.ScaleX = pose.ScaleX;
            existing.ScaleY = pose.ScaleY;
            _selectedKeyframe = existing;
            Timeline.SetSingleKeySelection(boneId, existing);
            return existing;
        }

        var easing = EasingCombo.SelectedItem is EasingType e ? e : EasingType.Linear;
        var kf = new BoneKeyframe
        {
            Time = Math.Round(time, 4),
            X = pose.X,
            Y = pose.Y,
            Rotation = pose.Rotation,
            ScaleX = pose.ScaleX,
            ScaleY = pose.ScaleY,
            Easing = easing
        };
        track.Keyframes.Add(kf);
        track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
        _selectedKeyframe = kf;
        Timeline.SetSingleKeySelection(boneId, kf);
        return kf;
    }

    // --- Mode & View Controls ---

    private void SetupModeBtn_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        _isSetupMode = true;
        RefreshAllUi();
    }

    private void AnimateModeBtn_Click(object sender, RoutedEventArgs e)
    {
        _isSetupMode = false;
        RefreshAllUi();
    }

    private void ViewportOptions_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || Viewport == null) return;
        Viewport.ShowBones = ShowBonesCheck.IsChecked == true;
        Viewport.ShowGrid = ShowGridCheck.IsChecked == true;
        Viewport.ShowBoneNames = ShowNamesCheck.IsChecked == true;
        Viewport.ShowMeshOverlay = ShowMeshCheck.IsChecked == true;
        Viewport.ShowOnionSkin = ShowOnionSkinCheck.IsChecked == true;
        Viewport.ShowGroundLine = ShowGroundCheck.IsChecked == true;
        Viewport.ShowExportFrame = ShowExportFrameCheck.IsChecked == true;
        Viewport.ShowSpriteSelectionBox = ShowSelBoxCheck.IsChecked == true;
        SelBoxPadSpinner.IsEnabled = Viewport.ShowSpriteSelectionBox;
        bool filter = TextureFilterCheck.IsChecked == true;
        Viewport.TextureFiltering = filter;
        Viewport.LivePixelArtFx = LivePixelFxCheck.IsChecked == true;
        PixelFxScaleSpinner.IsEnabled = Viewport.LivePixelArtFx;
        if (_project != null)
            _project.ExportSettings.TextureFiltering = filter;
        Viewport.Refresh();
        _previewWindow?.UpdateProjectContext(_project!, _activeClip, _currentTime);
    }

    private void PixelFxScaleSpinner_ValueChanged(double val)
    {
        if (_suppressUiEvents || _project == null) return;
        _project.ExportSettings.PixelArt.PixelScale = Math.Clamp((int)Math.Round(val), 1, 16);
        Viewport.Refresh();
        _previewWindow?.UpdateProjectContext(_project, _activeClip, _currentTime);
    }

    private void SelBoxPadSpinner_ValueChanged(double val)
    {
        if (_suppressUiEvents || Viewport == null) return;
        Viewport.SpriteSelectionBoxPadding = val;
        Viewport.Refresh();
    }

    private void SpriteGizmoBtn_Click(object sender, RoutedEventArgs e)
    {
        Viewport.EditSpriteGizmo = SpriteGizmoBtn.IsChecked == true;
        if (Viewport.EditSpriteGizmo && Viewport.IsWeightPaintMode)
        {
            Viewport.IsWeightPaintMode = false;
            WeightPaintModeBtn.IsChecked = false;
        }
        Viewport.Refresh();
    }

    private void LoadReferenceImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Load Reference Sketch / Background Image",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(dlg.FileName, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            Viewport.ReferenceImage = bmp;
            Viewport.Refresh();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not load reference image:\n{ex.Message}", "Reference Image", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearReferenceImage_Click(object sender, RoutedEventArgs e)
    {
        Viewport.ReferenceImage = null;
        Viewport.Refresh();
    }

    private void SetGroundY_Click(object sender, RoutedEventArgs e)
    {
        string? input = PromptText("Ground Line Height", "Enter Ground Line world Y coordinate:", _project.GroundY.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        if (double.TryParse(input, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double gy))
        {
            RecordUndo();
            _project.GroundY = gy;
            Viewport.Refresh();
        }
    }

    // --- 2-Bone IK Constraints ---

    private void OnViewportIkTargetChanged(IkConstraint ik, Point newTarget)
    {
        if (_isSetupMode || _activeClip == null)
        {
            ik.TargetX = newTarget.X;
            ik.TargetY = newTarget.Y;
        }
        else
        {
            ik.TargetX = newTarget.X;
            ik.TargetY = newTarget.Y;
            var track = _activeClip.GetOrCreateIkTrack(ik.Id);
            var existing = track.Keyframes.FirstOrDefault(k => Math.Abs(k.Time - _currentTime) < 0.005);
            if (existing != null)
            {
                existing.TargetX = newTarget.X;
                existing.TargetY = newTarget.Y;
                existing.BendPositive = ik.BendPositive;
            }
            else
            {
                track.Keyframes.Add(new IkKeyframe
                {
                    Time = Math.Round(_currentTime, 4),
                    TargetX = newTarget.X,
                    TargetY = newTarget.Y,
                    BendPositive = ik.BendPositive,
                    Easing = EasingCombo.SelectedItem is EasingType e ? e : EasingType.Linear
                });
                track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
            }
        }
        Timeline.Refresh();
    }

    private void AddIkConstraint_Click(object sender, RoutedEventArgs e)
    {
        var lowerBone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (lowerBone == null || string.IsNullOrEmpty(lowerBone.ParentId))
        {
            MessageBox.Show("Select a child bone (e.g. Forearm or Shin) that has a parent bone to create a 2-Bone IK chain.",
                "Create 2-Bone IK", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var upperBone = _project.Bones.FirstOrDefault(b => b.Id == lowerBone.ParentId);
        if (upperBone == null) return;

        RecordUndo();
        var transforms = SkeletonSolver.Solve(_project, _activeClip, _currentTime, _isSetupMode);
        var tip = transforms.TryGetValue(lowerBone.Id, out var loTf) ? loTf.WorldTip : new Point(0, 0);

        var ik = new IkConstraint
        {
            Name = lowerBone.Name,
            UpperBoneId = upperBone.Id,
            LowerBoneId = lowerBone.Id,
            TargetX = Math.Round(tip.X, 2),
            TargetY = Math.Round(tip.Y, 2),
            BendPositive = true,
            Enabled = true
        };
        _project.IkConstraints.Add(ik);
        _selectedIkId = ik.Id;
        Viewport.SelectedIkId = ik.Id;
        _isSetupMode = false; // Switch to Animate Mode so IK is immediately active
        RefreshAllUi();
    }

    private void FlipIkBend_Click(object sender, RoutedEventArgs e)
    {
        var ik = _project.IkConstraints.FirstOrDefault(c => c.Id == _selectedIkId)
                 ?? _project.IkConstraints.FirstOrDefault(c => c.LowerBoneId == _selectedBoneId || c.UpperBoneId == _selectedBoneId)
                 ?? _project.IkConstraints.FirstOrDefault();
        if (ik == null) return;

        RecordUndo();
        ik.BendPositive = !ik.BendPositive;
        if (!_isSetupMode && _activeClip != null)
        {
            var track = _activeClip.FindIkTrack(ik.Id);
            var existing = track?.Keyframes.FirstOrDefault(k => Math.Abs(k.Time - _currentTime) < 0.005);
            if (existing != null) existing.BendPositive = ik.BendPositive;
        }
        Viewport.Refresh();
    }

    private void DeleteIkConstraint_Click(object sender, RoutedEventArgs e)
    {
        var ik = _project.IkConstraints.FirstOrDefault(c => c.Id == _selectedIkId)
                 ?? _project.IkConstraints.FirstOrDefault(c => c.LowerBoneId == _selectedBoneId || c.UpperBoneId == _selectedBoneId);
        if (ik == null) return;

        RecordUndo();
        _project.IkConstraints.Remove(ik);
        foreach (var clip in _project.Animations)
            clip.IkTracks.RemoveAll(t => t.ConstraintId == ik.Id);
        _selectedIkId = _project.IkConstraints.FirstOrDefault()?.Id;
        Viewport.SelectedIkId = _selectedIkId;
        RefreshAllUi();
    }

    // --- Sprite Visibility Keyframing ---

    private void UpsertSpriteKeyframe(
        SpriteAttachment spr,
        double time,
        bool visible,
        double alpha,
        double offX,
        double offY,
        double scaleX,
        double scaleY)
    {
        if (_activeClip == null) return;
        var easing = EasingCombo.SelectedItem is EasingType es ? es : EasingType.Linear;
        var track = _activeClip.GetOrCreateSpriteTrack(spr.Id);
        track.Keyframes.RemoveAll(k => Math.Abs(k.Time - time) < 0.005);
        track.Keyframes.Add(new SpriteVisibilityKeyframe
        {
            Time = Math.Round(time, 4),
            Visible = visible,
            Alpha = Math.Clamp(alpha, 0.0, 1.0),
            OffsetX = offX,
            OffsetY = offY,
            ScaleX = scaleX,
            ScaleY = scaleY,
            Easing = easing
        });
        track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    private void KeySpriteVis_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null || string.IsNullOrEmpty(_selectedSpriteId)) return;
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;

        RecordUndo();
        UpsertSpriteKeyframe(
            spr,
            _currentTime,
            SpriteVisibleCheck.IsChecked == true,
            SpriteAlphaSpinner.Value,
            SpriteOffXSpinner.Value,
            SpriteOffYSpinner.Value,
            SpriteScaleXSpinner.Value,
            SpriteScaleYSpinner.Value);
        Viewport.Refresh();
    }

    // --- Full Pose Copy / Paste / Mirror (L <-> R) ---

    private void CopyPose_Click(object sender, RoutedEventArgs e)
    {
        _poseClipboard.Clear();
        foreach (var bone in _project.Bones)
        {
            _poseClipboard[bone.Id] = SkeletonSolver.EvaluateLocalPose(bone, _activeClip, _currentTime, _isSetupMode);
        }
    }

    private void PastePose_Click(object sender, RoutedEventArgs e)
    {
        if (_poseClipboard.Count == 0) return;
        RecordUndo();
        foreach (var bone in _project.Bones)
        {
            if (!_poseClipboard.TryGetValue(bone.Id, out var pose)) continue;
            if (_isSetupMode || _activeClip == null)
            {
                bone.X = pose.X; bone.Y = pose.Y; bone.Rotation = pose.Rotation;
                bone.ScaleX = pose.ScaleX; bone.ScaleY = pose.ScaleY;
            }
            else
            {
                UpsertKeyframe(bone.Id, _currentTime, pose);
            }
        }
        RefreshAllUi();
    }

    private void MirrorPose_Click(object sender, RoutedEventArgs e)
    {
        RecordUndo();
        var currentPoses = _project.Bones.ToDictionary(
            b => b.Id,
            b => SkeletonSolver.EvaluateLocalPose(b, _activeClip, _currentTime, _isSetupMode));

        var byName = _project.Bones.ToDictionary(b => b.Name, b => b, StringComparer.OrdinalIgnoreCase);
        var handled = new HashSet<string>();

        foreach (var bone in _project.Bones)
        {
            if (handled.Contains(bone.Id)) continue;

            string? counterpartName = GetMirrorBoneName(bone.Name);
            if (counterpartName != null && byName.TryGetValue(counterpartName, out var other) && other.Id != bone.Id)
            {
                handled.Add(bone.Id);
                handled.Add(other.Id);

                var pA = currentPoses[bone.Id];
                var pB = currentPoses[other.Id];

                var newA = new LocalPose(pB.X, -pB.Y, -pB.Rotation, pB.ScaleX, pB.ScaleY);
                var newB = new LocalPose(pA.X, -pA.Y, -pA.Rotation, pA.ScaleX, pA.ScaleY);

                ApplyBonePose(bone, newA);
                ApplyBonePose(other, newB);
            }
            else
            {
                // Center bone: flip rotation
                var p = currentPoses[bone.Id];
                ApplyBonePose(bone, new LocalPose(p.X, p.Y, -p.Rotation, p.ScaleX, p.ScaleY));
            }
        }

        RefreshAllUi();
    }

    private void ApplyBonePose(Bone bone, LocalPose pose)
    {
        if (_isSetupMode || _activeClip == null)
        {
            bone.X = pose.X; bone.Y = pose.Y; bone.Rotation = pose.Rotation;
            bone.ScaleX = pose.ScaleX; bone.ScaleY = pose.ScaleY;
        }
        else
        {
            UpsertKeyframe(bone.Id, _currentTime, pose);
        }
    }

    private static string? GetMirrorBoneName(string name)
    {
        if (name.EndsWith("_L", StringComparison.OrdinalIgnoreCase)) return name[..^2] + "_R";
        if (name.EndsWith("_R", StringComparison.OrdinalIgnoreCase)) return name[..^2] + "_L";
        if (name.StartsWith("Left", StringComparison.OrdinalIgnoreCase)) return "Right" + name[4..];
        if (name.StartsWith("Right", StringComparison.OrdinalIgnoreCase)) return "Left" + name[5..];
        if (name.EndsWith("Left", StringComparison.OrdinalIgnoreCase)) return name[..^4] + "Right";
        if (name.EndsWith("Right", StringComparison.OrdinalIgnoreCase)) return name[..^5] + "Left";
        return null;
    }

    private void ResetCamera_Click(object sender, RoutedEventArgs e)
    {
        Viewport.ResetCamera();
    }

    private void OpenPreviewWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_previewWindow != null)
        {
            _previewWindow.Activate();
            _previewWindow.UpdateProjectContext(_project, _activeClip, _currentTime);
            return;
        }

        _previewWindow = new PreviewWindow(_project, _activeClip, _currentTime)
        {
            Owner = this
        };
        _previewWindow.Closed += (_, _) => _previewWindow = null;
        _previewWindow.Show();
    }

    private void OpenExportFrameSettings_Click(object sender, RoutedEventArgs e)
    {
        RecordUndo();
        var dlg = new ExportFrameSettingsDialog(_project, _activeClip, ShowExportFrameCheck.IsChecked == true)
        {
            Owner = this
        };
        dlg.SettingsChanged += showBox =>
        {
            _suppressUiEvents = true;
            ShowExportFrameCheck.IsChecked = showBox;
            Viewport.ShowExportFrame = showBox;
            _suppressUiEvents = false;
            Viewport.Refresh();
        };
        dlg.ShowDialog();
        RefreshAllUi();
    }

    private void ToggleBoneVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is Bone bone)
        {
            RecordUndo();
            bone.Visible = !bone.Visible;
            RefreshAllUi();
            e.Handled = true;
        }
    }

    private void ShowAllBones_Click(object sender, RoutedEventArgs e)
    {
        if (_project.Bones.All(b => b.Visible)) return;
        RecordUndo();
        foreach (var b in _project.Bones)
            b.Visible = true;
        RefreshAllUi();
    }

    // --- Bone Hierarchy Actions ---

    private void BoneListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (BoneListBox.SelectedItem is BoneListItem item)
        {
            SelectBone(item.Bone.Id);
        }
    }

    private void AddRootBone_Click(object sender, RoutedEventArgs e)
    {
        RecordUndo();
        var bone = new Bone
        {
            Name = $"Bone_{_project.Bones.Count + 1}",
            ParentId = null,
            X = 0,
            Y = 0,
            Rotation = -90,
            Length = 50
        };
        _project.Bones.Add(bone);
        SelectBone(bone.Id);
    }

    private void AddChildBone_Click(object sender, RoutedEventArgs e)
    {
        RecordUndo();
        var parent = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        var bone = new Bone
        {
            Name = $"Bone_{_project.Bones.Count + 1}",
            ParentId = parent?.Id,
            X = parent?.Length ?? 0,
            Y = 0,
            Rotation = 0,
            Length = 45
        };
        _project.Bones.Add(bone);
        SelectBone(bone.Id);
    }

    private void DuplicateBone_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_selectedBoneId)) return;
        var rootBone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (rootBone == null) return;

        RecordUndo();

        // Collect selected bone and all descendants in parent-before-child order
        var subtree = new List<Bone>();
        var childrenLookup = _project.Bones.ToLookup(b => b.ParentId ?? string.Empty);

        void Collect(Bone b)
        {
            subtree.Add(b);
            foreach (var child in childrenLookup[b.Id])
                Collect(child);
        }
        Collect(rootBone);

        // Map old bone IDs to newly created bone IDs
        var idMap = new Dictionary<string, string>(subtree.Count);
        const double rootOffset = 12.0;

        foreach (var orig in subtree)
        {
            bool isSubtreeRoot = orig.Id == rootBone.Id;
            var clone = new Bone
            {
                Name = isSubtreeRoot ? $"{orig.Name}_Copy" : orig.Name,
                ParentId = isSubtreeRoot
                    ? orig.ParentId
                    : (orig.ParentId != null && idMap.TryGetValue(orig.ParentId, out var newParent) ? newParent : orig.ParentId),
                X = orig.X + (isSubtreeRoot ? rootOffset : 0.0),
                Y = orig.Y + (isSubtreeRoot ? rootOffset : 0.0),
                Rotation = orig.Rotation,
                ScaleX = orig.ScaleX,
                ScaleY = orig.ScaleY,
                Length = orig.Length,
                ColorHex = orig.ColorHex
            };
            idMap[orig.Id] = clone.Id;
            _project.Bones.Add(clone);
        }

        // Duplicate sprites attached to any bone in the subtree
        int maxZ = _project.Sprites.Count > 0 ? _project.Sprites.Max(s => s.ZOrder) : 0;
        var origSprites = _project.Sprites
            .Where(s => s.BoneId != null && idMap.ContainsKey(s.BoneId))
            .OrderBy(s => s.ZOrder)
            .ToList();

        foreach (var spr in origSprites)
        {
            _project.Sprites.Add(new SpriteAttachment
            {
                Name = spr.Name,
                BoneId = idMap[spr.BoneId!],
                ImageBase64 = spr.ImageBase64,
                OffsetX = spr.OffsetX,
                OffsetY = spr.OffsetY,
                Rotation = spr.Rotation,
                ScaleX = spr.ScaleX,
                ScaleY = spr.ScaleY,
                PivotX = spr.PivotX,
                PivotY = spr.PivotY,
                ZOrder = ++maxZ,
                Visible = spr.Visible
            });
        }

        // Duplicate animation tracks & keyframes for the subtree across all clips
        foreach (var clip in _project.Animations)
        {
            var tracksToClone = clip.Tracks.Where(t => idMap.ContainsKey(t.BoneId)).ToList();
            foreach (var track in tracksToClone)
            {
                bool isSubtreeRoot = track.BoneId == rootBone.Id;
                var newTrack = new BoneTrack { BoneId = idMap[track.BoneId] };
                foreach (var kf in track.Keyframes)
                {
                    var clonedKf = kf.Clone();
                    if (isSubtreeRoot)
                    {
                        clonedKf.X += rootOffset;
                        clonedKf.Y += rootOffset;
                    }
                    newTrack.Keyframes.Add(clonedKf);
                }
                clip.Tracks.Add(newTrack);
            }
        }

        SelectBone(idMap[rootBone.Id]);
    }

    private void DeleteBone_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_selectedBoneId)) return;
        var bone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (bone == null) return;

        RecordUndo();

        foreach (var child in _project.Bones.Where(b => b.ParentId == bone.Id))
            child.ParentId = bone.ParentId;

        foreach (var spr in _project.Sprites)
        {
            if (spr.BoneId == bone.Id) spr.BoneId = null;
            spr.Bindings.RemoveAll(b => b.BoneId == bone.Id);
            spr.PaintedWeights.RemoveAll(p => p.BoneId == bone.Id);
        }

        foreach (var clip in _project.Animations)
            clip.Tracks.RemoveAll(t => t.BoneId == bone.Id);

        _project.Bones.Remove(bone);
        SelectBone(_project.Bones.FirstOrDefault()?.Id);
    }

    // --- Sprite Actions ---

    private void SpriteListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (SpriteListBox.SelectedItem is SpriteAttachment spr)
        {
            _selectedSpriteId = spr.Id;
            Viewport.SelectedSpriteId = _selectedSpriteId;
            _suppressUiEvents = true;
            RefreshSpriteInspector();
            _suppressUiEvents = false;
            Viewport.Refresh();
        }
    }

    private void ImportSprite_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Sprite Image(s)",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (dlg.ShowDialog() != true) return;

        RecordUndo();
        int maxZ = _project.Sprites.Count > 0 ? _project.Sprites.Max(s => s.ZOrder) : 0;

        foreach (string path in dlg.FileNames)
        {
            try
            {
                string b64 = ProjectSerializer.EncodeImageFileToBase64(path);
                var sprite = new SpriteAttachment
                {
                    Name = Path.GetFileName(path),
                    BoneId = _selectedBoneId,
                    ImageBase64 = b64,
                    SourcePath = path,
                    ZOrder = ++maxZ
                };
                _project.Sprites.Add(sprite);
                _selectedSpriteId = sprite.Id;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not import '{Path.GetFileName(path)}':\n{ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        RefreshAllUi();
    }

    private void OpenPackedTextureSlicer_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        var slicer = new PackedTextureSlicerDialog(_project, _selectedBoneId)
        {
            Owner = this
        };

        slicer.PieceAttached += (attachment, replaceExisting) =>
        {
            RecordUndo();

            if (replaceExisting && !string.IsNullOrEmpty(attachment.BoneId))
            {
                var toRemove = _project.Sprites.Where(s => s.BoneId == attachment.BoneId).ToList();
                foreach (var old in toRemove)
                {
                    ProjectSerializer.InvalidateSpriteCache(old.Id);
                    _project.Sprites.Remove(old);
                }
            }

            _project.Sprites.Add(attachment);
            _selectedSpriteId = attachment.Id;
            if (!string.IsNullOrEmpty(attachment.BoneId))
                _selectedBoneId = attachment.BoneId;

            RefreshAllUi();
        };

        slicer.ShowDialog();
    }

    private void SpriteZUp_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;
        RecordUndo();
        spr.ZOrder++;
        RefreshAllUi();
    }

    private void SpriteZDown_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;
        RecordUndo();
        spr.ZOrder--;
        RefreshAllUi();
    }

    private void DeleteSprite_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;
        RecordUndo();
        ProjectSerializer.InvalidateSpriteCache(spr.Id);
        MeshDeformer.InvalidatePixelCache(spr.Id);
        _project.Sprites.Remove(spr);
        SyncSpriteSelectionToBone(_selectedBoneId, fallbackToFirst: true);
        RefreshAllUi();
    }

    private void ReloadSpriteTexture_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;

        if (!string.IsNullOrEmpty(spr.SourcePath) && File.Exists(spr.SourcePath))
        {
            try
            {
                RecordUndo();
                ReloadSpriteFromDisk(spr, spr.SourcePath);
                RefreshAllUi();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not reload texture from '{spr.SourcePath}':\n{ex.Message}",
                    "Reload Texture Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        else
        {
            ReplaceSpriteTexture_Click(sender, e);
        }
    }

    private void ReplaceSpriteTexture_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;

        var dlg = new OpenFileDialog
        {
            Title = $"Select New Texture for '{spr.Name}'",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
        };
        if (!string.IsNullOrEmpty(spr.SourcePath))
        {
            string? dir = Path.GetDirectoryName(spr.SourcePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                dlg.InitialDirectory = dir;
        }

        if (dlg.ShowDialog() != true) return;

        try
        {
            RecordUndo();
            spr.SourcePath = dlg.FileName;
            spr.SourceRectX = 0;
            spr.SourceRectY = 0;
            spr.SourceRectW = 0;
            spr.SourceRectH = 0;
            ReloadSpriteFromDisk(spr, dlg.FileName);
            RefreshAllUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not load texture '{Path.GetFileName(dlg.FileName)}':\n{ex.Message}",
                "Replace Texture Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ReloadAllSpriteTextures_Click(object sender, RoutedEventArgs e)
    {
        var reloadable = _project.Sprites
            .Where(s => !string.IsNullOrEmpty(s.SourcePath) && File.Exists(s.SourcePath))
            .ToList();

        if (reloadable.Count == 0)
        {
            MessageBox.Show("No sprites have a linked disk file path yet. Use 'Replace Tex...' on a sprite to link it to a file.",
                "Reload All Textures", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndo();
        int count = 0;
        foreach (var spr in reloadable)
        {
            try
            {
                ReloadSpriteFromDisk(spr, spr.SourcePath!);
                count++;
            }
            catch
            {
                // Skip unreadable files
            }
        }
        RefreshAllUi();
        MessageBox.Show($"Reloaded {count} sprite texture(s) without changing any transforms.",
            "Reload Complete", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static void ReloadSpriteFromDisk(SpriteAttachment spr, string filePath)
    {
        if (spr.SourceRectW > 0 && spr.SourceRectH > 0)
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();

            int x = Math.Clamp(spr.SourceRectX, 0, Math.Max(0, bmp.PixelWidth - 1));
            int y = Math.Clamp(spr.SourceRectY, 0, Math.Max(0, bmp.PixelHeight - 1));
            int w = Math.Clamp(spr.SourceRectW, 1, bmp.PixelWidth - x);
            int h = Math.Clamp(spr.SourceRectH, 1, bmp.PixelHeight - y);

            var cropped = new System.Windows.Media.Imaging.CroppedBitmap(bmp, new Int32Rect(x, y, w, h));
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(cropped));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            spr.ImageBase64 = Convert.ToBase64String(ms.ToArray());
        }
        else
        {
            spr.ImageBase64 = ProjectSerializer.EncodeImageFileToBase64(filePath);
        }

        ProjectSerializer.InvalidateSpriteCache(spr.Id);
    }

    // --- Inspector Edits ---

    private void InspectorTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Keyboard.ClearFocus();
            Viewport.Focus();
        }
    }

    private void InspectorSlider_DragStarted()
    {
        RecordUndo();
    }

    private bool AnyBoneSliderDragging() =>
        BoneXSpinner.IsDraggingSlider || BoneYSpinner.IsDraggingSlider ||
        BoneRotSpinner.IsDraggingSlider || BoneLenSpinner.IsDraggingSlider ||
        BoneScaleXSpinner.IsDraggingSlider || BoneScaleYSpinner.IsDraggingSlider;

    private bool AnySpriteSliderDragging() =>
        SpriteOffXSpinner.IsDraggingSlider || SpriteOffYSpinner.IsDraggingSlider ||
        SpriteRotSpinner.IsDraggingSlider || SpriteZSpinner.IsDraggingSlider ||
        SpriteScaleXSpinner.IsDraggingSlider || SpriteScaleYSpinner.IsDraggingSlider ||
        SpritePivotXSpinner.IsDraggingSlider || SpritePivotYSpinner.IsDraggingSlider ||
        SpriteAlphaSpinner.IsDraggingSlider;

    private void BoneSpinner_ValueChanged(double _)
    {
        ApplyBoneInspectorChanges(recordUndo: !AnyBoneSliderDragging());
    }

    private void BoneInspector_Edited(object sender, RoutedEventArgs e)
    {
        ApplyBoneInspectorChanges(recordUndo: true);
    }

    private void ApplyBoneInspectorChanges(bool recordUndo = true)
    {
        if (_suppressUiEvents || _project == null) return;
        var bone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (bone == null) return;

        if (recordUndo)
            RecordUndo();

        bone.Name = string.IsNullOrWhiteSpace(BoneNameBox.Text) ? bone.Name : BoneNameBox.Text.Trim();
        bone.Visible = BoneVisibleCheck.IsChecked == true;

        var pose = new LocalPose(
            BoneXSpinner.Value,
            BoneYSpinner.Value,
            BoneRotSpinner.Value,
            BoneScaleXSpinner.Value,
            BoneScaleYSpinner.Value);

        if (_isSetupMode)
        {
            bone.X = pose.X;
            bone.Y = pose.Y;
            bone.Rotation = pose.Rotation;
            bone.ScaleX = pose.ScaleX;
            bone.ScaleY = pose.ScaleY;
            bone.Length = Math.Max(4.0, BoneLenSpinner.Value);
        }
        else if (_activeClip != null)
        {
            UpsertKeyframe(bone.Id, _currentTime, pose);
        }

        RefreshAllUi();
    }

    private void BoneParentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _project == null) return;
        var bone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (bone == null || BoneParentCombo.SelectedItem is not BoneOption opt) return;

        if (bone.ParentId == opt.BoneId) return;

        if (SkeletonSolver.WouldCreateCycle(_project, bone.Id, opt.BoneId))
        {
            MessageBox.Show("Cannot reparent a bone to one of its own descendants.", "Invalid Parent", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshAllUi();
            return;
        }

        RecordUndo();
        bone.ParentId = opt.BoneId;
        RefreshAllUi();
    }

    private void SpriteSpinner_ValueChanged(double _)
    {
        ApplySpriteInspectorChanges(recordUndo: !AnySpriteSliderDragging());
    }

    private void SpriteInspector_Edited(object sender, RoutedEventArgs e)
    {
        ApplySpriteInspectorChanges(recordUndo: true);
    }

    private void ApplySpriteInspectorChanges(bool recordUndo = true)
    {
        if (_suppressUiEvents || _project == null) return;
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;

        if (recordUndo)
            RecordUndo();

        spr.Name = string.IsNullOrWhiteSpace(SpriteNameBox.Text) ? spr.Name : SpriteNameBox.Text.Trim();
        double offX = SpriteOffXSpinner.Value;
        double offY = SpriteOffYSpinner.Value;
        spr.Rotation = SpriteRotSpinner.Value;
        spr.ZOrder = (int)Math.Round(SpriteZSpinner.Value);
        double scaleX = SpriteScaleXSpinner.Value;
        double scaleY = SpriteScaleYSpinner.Value;
        spr.PivotX = Math.Clamp(SpritePivotXSpinner.Value, 0.0, 1.0);
        spr.PivotY = Math.Clamp(SpritePivotYSpinner.Value, 0.0, 1.0);
        bool vis = SpriteVisibleCheck.IsChecked == true;
        double alpha = Math.Clamp(SpriteAlphaSpinner.Value, 0.0, 1.0);
        if (!_isSetupMode && _activeClip != null && AutoKeyBtn.IsChecked == true)
        {
            UpsertSpriteKeyframe(spr, _currentTime, vis, alpha, offX, offY, scaleX, scaleY);
        }
        else
        {
            spr.OffsetX = offX;
            spr.OffsetY = offY;
            spr.ScaleX = scaleX;
            spr.ScaleY = scaleY;
            spr.Visible = vis;
            spr.Alpha = alpha;
        }

        RefreshAllUi();
    }

    private void SpriteScale1x_Click(object sender, RoutedEventArgs e) => SetSelectedSpriteUniformScale(1.0);
    private void SpriteScale2x_Click(object sender, RoutedEventArgs e) => SetSelectedSpriteUniformScale(2.0);
    private void SpriteScale4x_Click(object sender, RoutedEventArgs e) => SetSelectedSpriteUniformScale(4.0);

    private void SetSelectedSpriteUniformScale(double scale)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;
        RecordUndo();

        var (offX, offY, curSx, curSy) = SkeletonSolver.EvaluateSpriteTransform(spr, _activeClip, _currentTime, _isSetupMode);
        double signX = curSx < 0 ? -1.0 : 1.0;
        double signY = curSy < 0 ? -1.0 : 1.0;
        double newSx = signX * scale;
        double newSy = signY * scale;

        if (!_isSetupMode && _activeClip != null && AutoKeyBtn.IsChecked == true)
        {
            bool vis = SkeletonSolver.EvaluateSpriteVisibility(spr, _activeClip, _currentTime, isSetupMode: false);
            double alpha = SkeletonSolver.EvaluateSpriteAlpha(spr, _activeClip, _currentTime, isSetupMode: false);
            UpsertSpriteKeyframe(spr, _currentTime, vis, alpha, offX, offY, newSx, newSy);
        }
        else
        {
            spr.ScaleX = newSx;
            spr.ScaleY = newSy;
        }

        RefreshAllUi();
    }

    private void SpriteBoneCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _project == null) return;
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null || SpriteBoneCombo.SelectedItem is not BoneOption opt) return;
        if (spr.BoneId == opt.BoneId) return;

        RecordUndo();
        spr.BoneId = opt.BoneId;
        Viewport.Refresh();
    }

    // --- Mesh Deformation, Squash & Skin Weights ---

    private bool AnyMeshSliderDragging() =>
        SquashStrengthSpinner.IsDraggingSlider || WeightRadiusSpinner.IsDraggingSlider ||
        WeightMultSpinner.IsDraggingSlider || WeightFalloffSpinner.IsDraggingSlider;

    private void SpriteMeshDeformCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _project == null) return;
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;

        RecordUndo();
        spr.UseMeshDeform = SpriteMeshDeformCheck.IsChecked == true;
        if (spr.UseMeshDeform && spr.Bindings.Count == 0)
        {
            var img = ProjectSerializer.GetSpriteImage(spr);
            if (img != null)
                MeshDeformer.AutoBindNearbyBones(spr, _project, img);
        }

        RefreshAllUi();
    }

    private void MeshSettingsSpinner_Changed(double _) => ApplyMeshSettings(recordUndo: !AnyMeshSliderDragging());
    private void MeshSettings_Changed(object sender, RoutedEventArgs e) => ApplyMeshSettings(recordUndo: true);

    private void ApplyMeshSettings(bool recordUndo)
    {
        if (_suppressUiEvents || _project == null) return;
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;

        if (recordUndo) RecordUndo();

        int newCols = Math.Clamp((int)Math.Round(MeshColsSpinner.Value), 2, 24);
        int newRows = Math.Clamp((int)Math.Round(MeshRowsSpinner.Value), 2, 24);
        if (newCols != spr.MeshCols || newRows != spr.MeshRows)
        {
            spr.MeshCols = newCols;
            spr.MeshRows = newRows;
            spr.PaintedWeights.Clear(); // Vertex indices change when grid resolution changes
        }

        spr.PreserveVolumeSquash = SpriteSquashCheck.IsChecked == true;
        spr.SquashStrength = Math.Clamp(SquashStrengthSpinner.Value, 0.0, 2.0);
        spr.WeightFalloff = Math.Clamp(WeightFalloffSpinner.Value, 0.5, 8.0);
        SquashStrengthSpinner.IsEnabled = spr.PreserveVolumeSquash;

        Viewport.Refresh();
    }

    private void AutoBindBones_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;
        var img = ProjectSerializer.GetSpriteImage(spr);
        if (img == null) return;

        RecordUndo();
        spr.UseMeshDeform = true;
        MeshDeformer.AutoBindNearbyBones(spr, _project, img);
        RefreshAllUi();
    }

    private void BindSelectedBone_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        var bone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (spr == null || bone == null) return;
        var img = ProjectSerializer.GetSpriteImage(spr);
        if (img == null) return;

        if (spr.Bindings.Any(b => b.BoneId == bone.Id))
        {
            _selectedBindingBoneId = bone.Id;
            RefreshAllUi();
            return;
        }

        RecordUndo();
        spr.UseMeshDeform = true;
        spr.Bindings.Add(new SpriteBoneBinding
        {
            BoneId = bone.Id,
            InfluenceRadius = Math.Max(45.0, bone.Length * 1.15),
            WeightMultiplier = 1.0
        });
        MeshDeformer.CaptureBindPose(spr, _project, img);
        _selectedBindingBoneId = bone.Id;
        RefreshAllUi();
    }

    private void UnbindBone_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null || string.IsNullOrEmpty(_selectedBindingBoneId)) return;

        RecordUndo();
        spr.Bindings.RemoveAll(b => b.BoneId == _selectedBindingBoneId);
        spr.PaintedWeights.RemoveAll(p => p.BoneId == _selectedBindingBoneId);
        _selectedBindingBoneId = spr.Bindings.FirstOrDefault()?.BoneId;
        RefreshAllUi();
    }

    private void RebindPose_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null) return;
        var img = ProjectSerializer.GetSpriteImage(spr);
        if (img == null) return;

        RecordUndo();
        MeshDeformer.CaptureBindPose(spr, _project, img);
        RefreshAllUi();
    }

    private void BoundBonesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (BoundBonesListBox.SelectedItem is BindingListItem item)
        {
            _selectedBindingBoneId = item.Binding.BoneId;
            Viewport.ActiveWeightBoneId = _selectedBindingBoneId;
            _suppressUiEvents = true;
            WeightRadiusSpinner.SetValueSilent(item.Binding.InfluenceRadius);
            WeightMultSpinner.SetValueSilent(item.Binding.WeightMultiplier);
            _suppressUiEvents = false;
            Viewport.Refresh();
        }
    }

    private void BindingSpinner_Changed(double _)
    {
        if (_suppressUiEvents || _project == null) return;
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        var binding = spr?.Bindings.FirstOrDefault(b => b.BoneId == _selectedBindingBoneId);
        if (binding == null) return;

        if (!AnyMeshSliderDragging())
            RecordUndo();

        binding.InfluenceRadius = Math.Clamp(WeightRadiusSpinner.Value, 8.0, 400.0);
        binding.WeightMultiplier = Math.Clamp(WeightMultSpinner.Value, 0.05, 5.0);
        Viewport.Refresh();
    }

    private void WeightPaintModeBtn_Click(object sender, RoutedEventArgs e)
    {
        Viewport.IsWeightPaintMode = WeightPaintModeBtn.IsChecked == true;
        WeightBrushPanel.IsEnabled = Viewport.IsWeightPaintMode;
        Viewport.Refresh();
    }

    private void ClearPaintedWeights_Click(object sender, RoutedEventArgs e)
    {
        var spr = _project.Sprites.FirstOrDefault(s => s.Id == _selectedSpriteId);
        if (spr == null || spr.PaintedWeights.Count == 0) return;

        RecordUndo();
        spr.PaintedWeights.Clear();
        Viewport.Refresh();
    }

    private void BrushSpinner_Changed(double _)
    {
        if (_suppressUiEvents) return;
        Viewport.WeightBrushRadius = Math.Clamp(BrushRadiusSpinner.Value, 6.0, 150.0);
        Viewport.WeightBrushStrength = Math.Clamp(BrushStrengthSpinner.Value, 0.05, 1.0);
        Viewport.Refresh();
    }

    // --- Animation Clips & Playback ---

    private void ClipCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (ClipCombo.SelectedItem is AnimationClip clip)
        {
            StopPlayback();
            _activeClip = clip;
            _currentTime = 0.0;
            _selectedKeyframe = null;
            RefreshAllUi();
        }
    }

    private void AddClip_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        RecordUndo();
        var clip = new AnimationClip
        {
            Name = $"Clip_{_project.Animations.Count + 1}",
            Duration = 1.0,
            Fps = 24,
            Loop = true
        };
        _project.Animations.Add(clip);
        _activeClip = clip;
        _currentTime = 0.0;
        _selectedKeyframe = null;
        RefreshAllUi();
    }

    private void RenameClip_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null) return;
        string? newName = PromptText("Rename Animation Clip", "Clip name:", _activeClip.Name);
        if (!string.IsNullOrWhiteSpace(newName))
        {
            RecordUndo();
            _activeClip.Name = newName.Trim();
            RefreshAllUi();
        }
    }

    private void DeleteClip_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null || _project.Animations.Count <= 1)
        {
            MessageBox.Show("Project must have at least one animation clip.", "Delete Clip", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        StopPlayback();
        RecordUndo();
        _project.Animations.Remove(_activeClip);
        _activeClip = _project.Animations[0];
        _currentTime = 0.0;
        _selectedKeyframe = null;
        RefreshAllUi();
    }

    private void PlaybackSpeedSpinner_ValueChanged(double val)
    {
        if (_suppressUiEvents) return;
        _playbackSpeed = Math.Clamp(val, 0.1, 4.0);
    }

    private void ClipSpinner_ValueChanged(double _)
    {
        ApplyClipSettings();
    }

    private void ClipSettings_Changed(object sender, RoutedEventArgs e)
    {
        ApplyClipSettings();
    }

    private void ApplyClipSettings()
    {
        if (_suppressUiEvents || _activeClip == null) return;
        RecordUndo();

        int frames = Math.Clamp((int)Math.Round(ClipFramesSpinner.Value), 1, 2400);
        int fps = Math.Clamp((int)Math.Round(ClipFpsSpinner.Value), 1, 120);

        _activeClip.Fps = fps;
        _activeClip.Duration = Math.Round(frames / (double)fps, 4);
        _activeClip.Loop = ClipLoopCheck.IsChecked == true;
        _activeClip.UseLoopRange = LoopRangeCheck.IsChecked == true;

        int loopStart = Math.Clamp((int)Math.Round(LoopStartSpinner.Value), 0, Math.Max(0, frames - 1));
        int loopEnd = Math.Clamp((int)Math.Round(LoopEndSpinner.Value), loopStart + 1, frames);
        _activeClip.LoopStartFrame = loopStart;
        _activeClip.LoopEndFrame = loopEnd;

        _currentTime = Math.Clamp(_currentTime, 0.0, _activeClip.Duration);
        RefreshAllUi();
    }

    private void RescaleClip_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null) return;
        StopPlayback();

        int oldFrames = _activeClip.TotalFrames;
        string? input = PromptText(
            "Rescale Animation",
            $"Current length: {oldFrames} frames ({_activeClip.Duration:0.##}s at {_activeClip.Fps} FPS).\nEnter new total frame count (scales all keyframes proportionally):",
            oldFrames.ToString());

        if (string.IsNullOrWhiteSpace(input)) return;
        if (!int.TryParse(input.Trim(), out int newFrames) || newFrames < 1 || newFrames > 2400)
        {
            MessageBox.Show("Please enter a valid frame count between 1 and 2400.", "Rescale", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (newFrames == oldFrames) return;

        RecordUndo();

        double scale = newFrames / (double)oldFrames;
        double newDuration = Math.Round(newFrames / (double)_activeClip.Fps, 4);
        double frameStep = 1.0 / _activeClip.Fps;

        foreach (var track in _activeClip.Tracks)
        {
            var scaled = new List<BoneKeyframe>();
            foreach (var kf in track.Keyframes)
            {
                double t = Math.Round((kf.Time * scale) / frameStep) * frameStep;
                kf.Time = Math.Clamp(Math.Round(t, 4), 0.0, newDuration);

                // Deduplicate if two keys land on the exact same frame after shrinking
                var existing = scaled.FirstOrDefault(k => Math.Abs(k.Time - kf.Time) < 0.0005);
                if (existing != null)
                {
                    scaled.Remove(existing);
                }
                scaled.Add(kf);
            }
            scaled.Sort((a, b) => a.Time.CompareTo(b.Time));
            track.Keyframes = scaled;
        }

        _activeClip.Duration = newDuration;
        _activeClip.LoopStartFrame = Math.Clamp((int)Math.Round(_activeClip.LoopStartFrame * scale), 0, Math.Max(0, newFrames - 1));
        _activeClip.LoopEndFrame = Math.Clamp((int)Math.Round(_activeClip.LoopEndFrame * scale), _activeClip.LoopStartFrame + 1, newFrames);
        _currentTime = Math.Clamp(_currentTime * scale, 0.0, newDuration);
        Timeline.ClearKeySelection();
        RefreshAllUi();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) StopPlayback();
        else StartPlayback();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        _currentTime = 0.0;
        RefreshAllUi();
    }

    private void StartPlayback()
    {
        if (_activeClip == null) return;
        _isSetupMode = false;
        _isPlaying = true;
        PlayPauseBtn.Content = "⏸ Pause";

        if (_activeClip.UseLoopRange)
        {
            double startT = _activeClip.FrameToTime(_activeClip.LoopStartFrame);
            double endT = _activeClip.FrameToTime(_activeClip.LoopEndFrame);
            if (_currentTime < startT || _currentTime >= endT)
                _currentTime = startT;
        }

        _playStopwatch.Restart();
        _lastTickSeconds = 0.0;
        _playTimer.Start();
        RefreshAllUi();
    }

    private void StopPlayback()
    {
        if (!_isPlaying) return;
        _isPlaying = false;
        _playTimer.Stop();
        _playStopwatch.Stop();
        PlayPauseBtn.Content = "▶ Play";
    }

    private void PlayTimer_Tick(object? sender, EventArgs e)
    {
        if (_activeClip == null) return;
        double now = _playStopwatch.Elapsed.TotalSeconds;
        double dt = (now - _lastTickSeconds) * _playbackSpeed;
        _lastTickSeconds = now;

        double rangeStart = _activeClip.UseLoopRange ? _activeClip.FrameToTime(_activeClip.LoopStartFrame) : 0.0;
        double rangeEnd = _activeClip.UseLoopRange
            ? Math.Max(rangeStart + 1.0 / Math.Max(1, _activeClip.Fps), _activeClip.FrameToTime(_activeClip.LoopEndFrame))
            : _activeClip.Duration;
        rangeEnd = Math.Min(rangeEnd, _activeClip.Duration);

        _currentTime += dt;
        if (_currentTime >= rangeEnd)
        {
            if (_activeClip.Loop)
            {
                double span = Math.Max(0.001, rangeEnd - rangeStart);
                _currentTime = rangeStart + ((_currentTime - rangeStart) % span);
            }
            else
            {
                _currentTime = rangeEnd;
                StopPlayback();
            }
        }

        Viewport.CurrentTime = _currentTime;
        Timeline.CurrentTime = _currentTime;
        UpdateTimeReadout();
        Viewport.Refresh();
        Timeline.Refresh();
        _previewWindow?.UpdateProjectContext(_project, _activeClip, _currentTime);
    }

    private void SetKey_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null || string.IsNullOrEmpty(_selectedBoneId)) return;
        var bone = _project.Bones.FirstOrDefault(b => b.Id == _selectedBoneId);
        if (bone == null) return;

        RecordUndo();
        var pose = SkeletonSolver.EvaluateLocalPose(bone, _activeClip, _currentTime, _isSetupMode);
        UpsertKeyframe(bone.Id, _currentTime, pose);
        Timeline.Refresh();
    }

    private void KeyAll_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null) return;
        RecordUndo();
        foreach (var bone in _project.Bones)
        {
            var pose = SkeletonSolver.EvaluateLocalPose(bone, _activeClip, _currentTime, _isSetupMode);
            UpsertKeyframe(bone.Id, _currentTime, pose);
        }
        Timeline.Refresh();
    }

    private void CopyKeys_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null) return;

        var selected = Timeline.SelectedKeyframes;
        if (selected.Count == 0 && !string.IsNullOrEmpty(_selectedBoneId))
        {
            var atPlayhead = FindKeyframeAtTime(_selectedBoneId, _currentTime);
            if (atPlayhead != null)
                selected = new List<Controls.SelectedKeyRef> { new(_selectedBoneId, atPlayhead) };
        }

        if (selected.Count == 0) return;

        double minTime = selected.Min(s => s.Keyframe.Time);
        _keyframeClipboard = selected
            .Select(s => new CopiedKey(s.BoneId, s.Keyframe.Time - minTime, s.Keyframe.Clone()))
            .ToList();
    }

    private void PasteKeys_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null || _keyframeClipboard.Count == 0) return;

        RecordUndo();
        double frameStep = 1.0 / Math.Max(1, _activeClip.Fps);
        Timeline.ClearKeySelection();

        foreach (var item in _keyframeClipboard)
        {
            // Only paste if target bone still exists
            if (!_project.Bones.Any(b => b.Id == item.BoneId)) continue;

            double targetTime = Math.Round((_currentTime + item.RelativeTime) / frameStep) * frameStep;
            targetTime = Math.Clamp(Math.Round(targetTime, 4), 0.0, _activeClip.Duration);

            var track = _activeClip.GetOrCreateTrack(item.BoneId);
            track.Keyframes.RemoveAll(k => Math.Abs(k.Time - targetTime) < 0.005);

            var pasted = item.Key.Clone();
            pasted.Time = targetTime;
            track.Keyframes.Add(pasted);
            track.Keyframes.Sort((a, b) => a.Time.CompareTo(b.Time));

            Timeline.SelectedKeyframes.Add(new Controls.SelectedKeyRef(item.BoneId, pasted));
            _selectedKeyframe = pasted;
        }

        RefreshAllUi();
    }

    private void DeleteKey_Click(object sender, RoutedEventArgs e)
    {
        if (_activeClip == null) return;

        if (Timeline.SelectedKeyframes.Count > 0)
        {
            RecordUndo();
            foreach (var sel in Timeline.SelectedKeyframes.ToList())
            {
                var tr = _activeClip.FindTrack(sel.BoneId);
                tr?.Keyframes.Remove(sel.Keyframe);
            }
            Timeline.ClearKeySelection();
            _selectedKeyframe = null;
            RefreshAllUi();
            return;
        }

        if (string.IsNullOrEmpty(_selectedBoneId)) return;
        var track = _activeClip.FindTrack(_selectedBoneId);
        if (track == null) return;

        var atTime = FindKeyframeAtTime(_selectedBoneId, _currentTime);
        if (atTime != null)
        {
            RecordUndo();
            track.Keyframes.Remove(atTime);
            _selectedKeyframe = null;
            RefreshAllUi();
        }
    }

    private void EasingCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (EasingCombo.SelectedItem is not EasingType easing) return;

        if (Timeline.SelectedKeyframes.Count > 0)
        {
            RecordUndo();
            foreach (var sel in Timeline.SelectedKeyframes)
                sel.Keyframe.Easing = easing;
            Viewport.Refresh();
        }
        else if (_selectedKeyframe != null && _selectedKeyframe.Easing != easing)
        {
            RecordUndo();
            _selectedKeyframe.Easing = easing;
            Viewport.Refresh();
        }
    }

    // --- File Menu (New, Open, Save, Export) ---

    private void NewEmpty_Click(object sender, RoutedEventArgs e)
    {
        LoadProject(SampleProjectFactory.CreateEmpty(), null);
    }

    private void LoadDemo_Click(object sender, RoutedEventArgs e)
    {
        LoadProject(SampleProjectFactory.CreateDemoRig(), null);
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open BoneAnim2D Project",
            Filter = "BoneAnim2D Project (*.boneanim.json)|*.boneanim.json|JSON Files (*.json)|*.json|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            var loaded = ProjectSerializer.Load(dlg.FileName);
            LoadProject(loaded, dlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load project:\n{ex.Message}", "Open Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveProject_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            SaveProjectAs_Click(sender, e);
            return;
        }

        try
        {
            ProjectSerializer.Save(_project, _currentFilePath);
            UpdateWindowTitle();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to save project:\n{ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveProjectAs_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Save BoneAnim2D Project",
            Filter = "BoneAnim2D Project (*.boneanim.json)|*.boneanim.json|JSON Files (*.json)|*.json",
            FileName = $"{_project.Name}.boneanim.json".Replace(' ', '_')
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            _project.Name = Path.GetFileNameWithoutExtension(dlg.FileName).Replace(".boneanim", "");
            ProjectSerializer.Save(_project, dlg.FileName);
            _currentFilePath = dlg.FileName;
            UpdateWindowTitle();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to save project:\n{ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportSpritesheet_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        var dialog = new ExportSpritesheetDialog(_project, _activeClip, openPixelArtTab: false)
        {
            Owner = this
        };
        dialog.ShowDialog();
        RefreshAllUi();
    }

    private void ExportPixelArt_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        var dialog = new ExportSpritesheetDialog(_project, _activeClip, openPixelArtTab: true)
        {
            Owner = this
        };
        dialog.ShowDialog();
        RefreshAllUi();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    // --- Keyboard Shortcuts ---

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Undo_Click(sender, e);
            e.Handled = true;
        }
        else if ((e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control) ||
                 (e.Key == Key.Z && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            Redo_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            DuplicateBone_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            PlayPause_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.K)
        {
            SetKey_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            CopyKeys_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
        {
            PasteKeys_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && (Timeline.SelectedKeyframes.Count > 0 || _selectedKeyframe != null))
        {
            DeleteKey_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SaveProject_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OpenProject_Click(sender, e);
            e.Handled = true;
        }
    }

    private string? PromptText(string title, string label, string defaultValue)
    {
        var win = new Window
        {
            Title = title,
            Width = 380,
            Height = 175,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("BgPanel")
        };

        var stack = new StackPanel { Margin = new Thickness(14) };
        stack.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var tb = new TextBox { Text = defaultValue, Margin = new Thickness(0, 0, 0, 12) };
        tb.SelectAll();
        stack.Children.Add(tb);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Width = 70, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 70, IsCancel = true };
        ok.Click += (_, _) => { win.DialogResult = true; win.Close(); };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        stack.Children.Add(btns);

        win.Content = stack;
        win.Loaded += (_, _) => tb.Focus();

        return win.ShowDialog() == true ? tb.Text : null;
    }
}
