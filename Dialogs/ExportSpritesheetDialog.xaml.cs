using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using BoneAnim2D.Engine;
using BoneAnim2D.Models;

namespace BoneAnim2D.Dialogs;

public partial class ExportSpritesheetDialog : Window
{
    private readonly ProjectData _project;
    private bool _initializing = true;

    public ExportSpritesheetDialog(ProjectData project, AnimationClip? initialClip, bool openPixelArtTab = false)
    {
        InitializeComponent();
        _project = project;
        _project.ExportSettings.PixelArt ??= new PixelArtSettings();

        ClipCombo.ItemsSource = _project.Animations;
        ClipCombo.SelectedItem = initialClip ?? _project.Animations.FirstOrDefault();

        LayoutCombo.ItemsSource = Enum.GetValues<SpritesheetLayout>();
        FitModeCombo.ItemsSource = Enum.GetValues<ExportFitMode>();
        PaletteModeCombo.ItemsSource = Enum.GetValues<PixelPaletteMode>();
        PresetPaletteCombo.ItemsSource = PixelArtProcessor.PresetPalettes.Keys.ToList();
        OutlineModeCombo.ItemsSource = Enum.GetValues<PixelOutlineMode>();
        SamplingModeCombo.ItemsSource = Enum.GetValues<PixelSamplingMode>();

        var s = _project.ExportSettings;
        var pa = s.PixelArt;

        if (openPixelArtTab)
        {
            pa.Enabled = true;
            SettingsTabs.SelectedItem = PixelArtTab;
        }

        // General settings
        FrameWidthSpinner.SetValueSilent(s.FrameWidth);
        FrameHeightSpinner.SetValueSilent(s.FrameHeight);
        ExportFpsSpinner.SetValueSilent(s.ExportFps);
        PaddingSpinner.SetValueSilent(s.Padding);
        LayoutCombo.SelectedItem = s.Layout;
        ColumnsSpinner.SetValueSilent(s.GridColumns);
        FitModeCombo.SelectedItem = s.FitMode;
        CharOffXSpinner.SetValueSilent(s.CharacterOffsetX);
        CharOffYSpinner.SetValueSilent(s.CharacterOffsetY);
        TextureFilterExportCheck.IsChecked = s.TextureFiltering;
        CamXSpinner.SetValueSilent(s.CameraX);
        CamYSpinner.SetValueSilent(s.CameraY);
        ZoomSpinner.SetValueSilent(s.Zoom);

        // Pixel Cleanup & Anti-Jaggie settings
        CleanupEnabledCheck.IsChecked = pa.CleanupEnabled;
        GeneralCleanupMirrorCheck.IsChecked = pa.CleanupEnabled;
        SamplingModeCombo.SelectedItem = pa.SamplingMode;
        CornerCoverageSpinner.SetValueSilent(pa.CornerCoverage);
        BumpClipLevelSpinner.SetValueSilent(pa.BumpClipLevel);
        CleanupPassesSpinner.SetValueSilent(pa.CleanupPasses);
        FillNotchesCheck.IsChecked = pa.FillNotches;
        CleanInteriorNoiseCheck.IsChecked = pa.CleanInteriorNoise;
        ChamferOutlineCornersCheck.IsChecked = pa.ChamferOutlineCorners;

        // Pixel Art settings
        PixelArtEnabledCheck.IsChecked = pa.Enabled;
        PixelScaleSpinner.SetValueSilent(pa.PixelScale);
        AlphaThresholdSpinner.SetValueSilent(pa.AlphaThreshold);
        OutputScaleSpinner.SetValueSilent(pa.OutputScale);
        ShadingStepsSpinner.SetValueSilent(pa.ShadingSteps);
        BrightnessSpinner.SetValueSilent(pa.Brightness);
        ContrastSpinner.SetValueSilent(pa.Contrast);
        SaturationSpinner.SetValueSilent(pa.Saturation);
        UpscaleBackCheck.IsChecked = pa.UpscaleToFrameSize;
        PaletteModeCombo.SelectedItem = pa.PaletteMode;
        PresetPaletteCombo.SelectedItem = PixelArtProcessor.PresetPalettes.ContainsKey(pa.PresetPaletteName)
            ? pa.PresetPaletteName
            : PixelArtProcessor.PresetPalettes.Keys.First();
        MaxColorsSpinner.SetValueSilent(pa.MaxColors);
        DitherCheck.IsChecked = pa.OrderedDithering;
        DitherStrengthSpinner.SetValueSilent(pa.DitherStrength);
        OutlineModeCombo.SelectedItem = pa.OutlineMode;
        OutlineThickSpinner.SetValueSilent(pa.OutlineThickness);
        OutlineColorBox.Text = pa.OutlineColorHex;
        OutlineEachPartCheck.IsChecked = pa.OutlineEachPart;
        AutoTintOutlineCheck.IsChecked = pa.AutoTintOutline;

        _initializing = false;
        UpdatePreview();
    }

    private void ReadSettingsFromUi()
    {
        var s = _project.ExportSettings;
        var pa = s.PixelArt;

        s.FrameWidth = Math.Clamp((int)Math.Round(FrameWidthSpinner.Value), 16, 2048);
        s.FrameHeight = Math.Clamp((int)Math.Round(FrameHeightSpinner.Value), 16, 2048);
        s.ExportFps = Math.Clamp((int)Math.Round(ExportFpsSpinner.Value), 1, 120);
        s.Padding = Math.Clamp((int)Math.Round(PaddingSpinner.Value), 0, 64);
        s.GridColumns = Math.Clamp((int)Math.Round(ColumnsSpinner.Value), 1, 128);
        if (LayoutCombo.SelectedItem is SpritesheetLayout layout) s.Layout = layout;
        if (FitModeCombo.SelectedItem is ExportFitMode fitMode) s.FitMode = fitMode;
        s.AutoFit = s.FitMode == ExportFitMode.ScaleToFit;
        s.CharacterOffsetX = CharOffXSpinner.Value;
        s.CharacterOffsetY = CharOffYSpinner.Value;
        s.TextureFiltering = TextureFilterExportCheck.IsChecked == true;
        s.CameraX = CamXSpinner.Value;
        s.CameraY = CamYSpinner.Value;
        s.Zoom = Math.Clamp(ZoomSpinner.Value, 0.05, 10.0);

        pa.CleanupEnabled = CleanupEnabledCheck.IsChecked == true;
        if (SamplingModeCombo.SelectedItem is PixelSamplingMode sm) pa.SamplingMode = sm;
        pa.CornerCoverage = Math.Clamp(CornerCoverageSpinner.Value, 0.15, 0.90);
        pa.BumpClipLevel = Math.Clamp((int)Math.Round(BumpClipLevelSpinner.Value), 0, 3);
        pa.CleanupPasses = Math.Clamp((int)Math.Round(CleanupPassesSpinner.Value), 1, 3);
        pa.FillNotches = FillNotchesCheck.IsChecked == true;
        pa.CleanInteriorNoise = CleanInteriorNoiseCheck.IsChecked == true;
        pa.ChamferOutlineCorners = ChamferOutlineCornersCheck.IsChecked == true;

        pa.Enabled = PixelArtEnabledCheck.IsChecked == true;
        pa.PixelScale = Math.Clamp((int)Math.Round(PixelScaleSpinner.Value), 1, 16);
        pa.AlphaThreshold = Math.Clamp((int)Math.Round(AlphaThresholdSpinner.Value), 1, 254);
        pa.OutputScale = Math.Clamp((int)Math.Round(OutputScaleSpinner.Value), 1, 8);
        pa.ShadingSteps = Math.Clamp((int)Math.Round(ShadingStepsSpinner.Value), 0, 12);
        pa.Brightness = Math.Clamp(BrightnessSpinner.Value, -0.5, 0.5);
        pa.Contrast = Math.Clamp(ContrastSpinner.Value, 0.5, 2.0);
        pa.Saturation = Math.Clamp(SaturationSpinner.Value, 0.0, 2.0);
        pa.UpscaleToFrameSize = UpscaleBackCheck.IsChecked == true;
        if (PaletteModeCombo.SelectedItem is PixelPaletteMode pm) pa.PaletteMode = pm;
        if (PresetPaletteCombo.SelectedItem is string presetName) pa.PresetPaletteName = presetName;
        pa.MaxColors = Math.Clamp((int)Math.Round(MaxColorsSpinner.Value), 2, 64);
        pa.OrderedDithering = DitherCheck.IsChecked == true;
        pa.DitherStrength = Math.Clamp(DitherStrengthSpinner.Value, 0.0, 1.0);
        if (OutlineModeCombo.SelectedItem is PixelOutlineMode om) pa.OutlineMode = om;
        pa.OutlineThickness = Math.Clamp((int)Math.Round(OutlineThickSpinner.Value), 1, 3);
        pa.OutlineColorHex = string.IsNullOrWhiteSpace(OutlineColorBox.Text) ? "#14101C" : OutlineColorBox.Text.Trim();
        pa.OutlineEachPart = OutlineEachPartCheck.IsChecked == true;
        pa.AutoTintOutline = AutoTintOutlineCheck.IsChecked == true;

        // Update UI enable/visibility states
        bool allInOne = AllClipsSingleSheetCheck.IsChecked == true;
        ClipCombo.IsEnabled = !allInOne;
        LayoutCombo.IsEnabled = !allInOne;
        CamXSpinner.IsEnabled = s.FitMode == ExportFitMode.ClipToFrame;
        CamYSpinner.IsEnabled = s.FitMode == ExportFitMode.ClipToFrame;
        ZoomSpinner.IsEnabled = s.FitMode != ExportFitMode.ScaleToFit;
        ColumnsSpinner.IsEnabled = !allInOne && s.Layout == SpritesheetLayout.Grid;
        CleanupOptionsPanel.IsEnabled = pa.CleanupEnabled;
        CornerCoveragePanel.IsEnabled = pa.CleanupEnabled && pa.SamplingMode == PixelSamplingMode.RotSpriteSupersample;
        CleanupPassesSpinner.IsEnabled = pa.CleanupEnabled && pa.BumpClipLevel > 0;
        GeneralCleanupMirrorCheck.IsEnabled = !s.TextureFiltering || pa.Enabled;
        PixelArtOptionsPanel.IsEnabled = pa.Enabled;

        PresetPalettePanel.Visibility = pa.PaletteMode == PixelPaletteMode.Preset ? Visibility.Visible : Visibility.Collapsed;
        MaxColorsPanel.Visibility = (pa.PaletteMode == PixelPaletteMode.AutoExtract || pa.PaletteMode == PixelPaletteMode.Posterize)
            ? Visibility.Visible : Visibility.Collapsed;
        MaxColorsLabel.Text = pa.PaletteMode == PixelPaletteMode.Posterize ? "Levels per Channel (2..16)" : "Max Adaptive Colors (2..64)";
        CustomPalettePanel.Visibility = pa.PaletteMode == PixelPaletteMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        DitherStrengthPanel.IsEnabled = pa.OrderedDithering;

        bool hasOutline = pa.OutlineMode != PixelOutlineMode.None;
        OutlineThickSpinner.IsEnabled = hasOutline;
        OutlineColorBox.IsEnabled = (hasOutline && !pa.AutoTintOutline) || pa.OutlineEachPart;
        AutoTintOutlineCheck.IsEnabled = hasOutline;
        OutputScaleSpinner.IsEnabled = !pa.UpscaleToFrameSize;

        if (PixelArtProcessor.TryParseHexColor(pa.OutlineColorHex, out var outCol))
            OutlineColorSwatch.Background = new SolidColorBrush(outCol);

        // Preview scaling mode: always crisp NearestNeighbor in Pixel Art mode
        RenderOptions.SetBitmapScalingMode(
            PreviewImage,
            (pa.Enabled || !s.TextureFiltering) ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
    }

    private void UpdatePaletteSwatches(List<Color>? colors)
    {
        PaletteSwatchesPanel.Children.Clear();
        if (colors == null || colors.Count == 0)
        {
            PaletteSwatchesPanel.Children.Add(new TextBlock
            {
                Text = _project.ExportSettings.PixelArt.PaletteMode == PixelPaletteMode.Posterize
                    ? "Uniform RGB channel posterization"
                    : "No fixed palette (original colors)",
                FontSize = 11,
                Foreground = (Brush)FindResource("TextSecondary"),
                Margin = new Thickness(4, 2, 4, 2)
            });
            return;
        }

        foreach (var c in colors.Take(48))
        {
            PaletteSwatchesPanel.Children.Add(new Border
            {
                Width = 14,
                Height = 14,
                Margin = new Thickness(1.5),
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(c),
                BorderBrush = new SolidColorBrush(Color.FromRgb(20, 22, 27)),
                BorderThickness = new Thickness(0.8),
                ToolTip = $"#{c.R:X2}{c.G:X2}{c.B:X2}"
            });
        }
    }

    private void UpdatePreview()
    {
        if (_initializing) return;
        ReadSettingsFromUi();

        try
        {
            bool showGuides = GuidesCheck.IsChecked == true;
            bool allInOne = AllClipsSingleSheetCheck.IsChecked == true;
            var pa = _project.ExportSettings.PixelArt;

            if (allInOne)
            {
                var (result, clipRows) = SpritesheetExporter.RenderAllClipsSpritesheet(_project, _project.ExportSettings, showGuides);
                PreviewImage.Source = result.Bitmap;

                PreviewHeaderText.Text = pa.Enabled
                    ? $"ALL CLIPS PIXEL ART ({result.ActualFrameWidth}×{result.ActualFrameHeight} px per frame)"
                    : "ALL CLIPS COMBINED SPRITESHEET (1 Row per Clip)";

                UpdatePaletteSwatches(result.ResolvedPalette ?? PixelArtProcessor.GetPreviewPaletteColors(pa));

                SummaryText.Text =
                    $"Clips: {clipRows.Count} (1 row each) | Total Frames: {result.FrameCount}\n" +
                    $"Grid: {result.Columns} × {result.Rows} | Cell: {result.ActualFrameWidth} × {result.ActualFrameHeight} px\n" +
                    $"Sheet Size: {result.SheetWidth} × {result.SheetHeight} px";
            }
            else
            {
                if (ClipCombo.SelectedItem is not AnimationClip clip)
                {
                    SummaryText.Text = "No animation clip available.";
                    PreviewImage.Source = null;
                    return;
                }

                var result = SpritesheetExporter.RenderSpritesheet(_project, clip, _project.ExportSettings, showGuides);
                PreviewImage.Source = result.Bitmap;

                PreviewHeaderText.Text = pa.Enabled
                    ? $"PIXEL ART PREVIEW ({result.ActualFrameWidth}×{result.ActualFrameHeight} px per frame)"
                    : "SPRITESHEET PREVIEW (Transparent PNG)";

                UpdatePaletteSwatches(result.ResolvedPalette ?? PixelArtProcessor.GetPreviewPaletteColors(pa));

                SummaryText.Text =
                    $"Clip: {clip.Name} ({clip.TotalFrames}f @ {clip.Fps} FPS)\n" +
                    $"Frames: {result.FrameCount} ({result.Columns} × {result.Rows}) | Cell: {result.ActualFrameWidth} × {result.ActualFrameHeight} px\n" +
                    $"Sheet Size: {result.SheetWidth} × {result.SheetHeight} px";
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"Preview error: {ex.Message}";
        }
    }

    private void SpinnerSettingsChanged(double _) => UpdatePreview();
    private void SettingsChanged(object sender, RoutedEventArgs e) => UpdatePreview();
    private void RefreshPreview_Click(object sender, RoutedEventArgs e) => UpdatePreview();

    private void GeneralCleanupMirror_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _initializing = true;
        CleanupEnabledCheck.IsChecked = GeneralCleanupMirrorCheck.IsChecked == true;
        _initializing = false;
        UpdatePreview();
    }

    private void CleanupEnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _initializing = true;
        GeneralCleanupMirrorCheck.IsChecked = CleanupEnabledCheck.IsChecked == true;
        _initializing = false;
        UpdatePreview();
    }

    private void CenterOnCharacter_Click(object sender, RoutedEventArgs e)
    {
        if (ClipCombo.SelectedItem is not AnimationClip clip) return;
        var times = SpritesheetExporter.GetSampleTimes(clip, _project.ExportSettings.ExportFps);
        var b = SpritesheetExporter.ComputeAnimationBounds(_project, clip, times);
        _project.ExportSettings.CameraX = Math.Round(b.X + b.Width / 2.0, 1);
        _project.ExportSettings.CameraY = Math.Round(b.Y + b.Height / 2.0, 1);
        _project.ExportSettings.CharacterOffsetX = 0;
        _project.ExportSettings.CharacterOffsetY = 0;

        _initializing = true;
        CamXSpinner.SetValueSilent(_project.ExportSettings.CameraX);
        CamYSpinner.SetValueSilent(_project.ExportSettings.CameraY);
        CharOffXSpinner.SetValueSilent(0);
        CharOffYSpinner.SetValueSilent(0);
        _initializing = false;
        UpdatePreview();
    }

    private void LoadCustomPalette_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Load Color Palette (.hex, .gpl, .txt, or .png)",
            Filter = "Palette Files (*.hex;*.gpl;*.txt;*.png;*.bmp)|*.hex;*.gpl;*.txt;*.png;*.bmp|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            var colors = PixelArtProcessor.LoadPaletteFromFile(dlg.FileName);
            if (colors.Count == 0)
            {
                MessageBox.Show("No valid colors found in that file.", "Load Palette", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _project.ExportSettings.PixelArt.CustomPaletteHex = colors;
            _project.ExportSettings.PixelArt.PaletteMode = PixelPaletteMode.Custom;
            PaletteModeCombo.SelectedItem = PixelPaletteMode.Custom;
            UpdatePreview();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load palette:\n{ex.Message}", "Palette Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportPng_Click(object sender, RoutedEventArgs e)
    {
        ReadSettingsFromUi();
        bool allInOne = AllClipsSingleSheetCheck.IsChecked == true;
        var clip = ClipCombo.SelectedItem as AnimationClip;
        if (!allInOne && clip == null)
        {
            MessageBox.Show("Please select an animation clip to export.", "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string suffix = _project.ExportSettings.PixelArt.Enabled ? "pixelart" : "spritesheet";
        string defaultName = allInOne
            ? $"{_project.Name}_all_clips_{suffix}.png".Replace(' ', '_')
            : $"{_project.Name}_{clip!.Name}_{suffix}.png".Replace(' ', '_');

        var dlg = new SaveFileDialog
        {
            Title = allInOne ? "Export Combined All-Clips Spritesheet PNG" : "Export Spritesheet PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = defaultName
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            SpritesheetRenderResult result;
            string jsonMsg = string.Empty;

            if (allInOne)
            {
                var combined = SpritesheetExporter.RenderAllClipsSpritesheet(_project, _project.ExportSettings, drawFrameGuides: false);
                result = combined.Result;
                SpritesheetExporter.SavePng(result.Bitmap, dlg.FileName);

                if (ExportJsonAtlasCheck.IsChecked == true)
                {
                    string jsonPath = System.IO.Path.ChangeExtension(dlg.FileName, ".json");
                    SpritesheetExporter.SaveAllClipsJsonAtlas(result, combined.ClipRows, _project.ExportSettings, dlg.FileName, jsonPath);
                    jsonMsg = $"\nAtlas JSON: {jsonPath}";
                }
            }
            else
            {
                result = SpritesheetExporter.RenderSpritesheet(_project, clip!, _project.ExportSettings, drawFrameGuides: false);
                SpritesheetExporter.SavePng(result.Bitmap, dlg.FileName);

                if (ExportJsonAtlasCheck.IsChecked == true)
                {
                    string jsonPath = System.IO.Path.ChangeExtension(dlg.FileName, ".json");
                    SpritesheetExporter.SaveJsonAtlas(result, clip!, _project.ExportSettings, dlg.FileName, jsonPath);
                    jsonMsg = $"\nAtlas JSON: {jsonPath}";
                }
            }

            MessageBox.Show(
                $"Spritesheet exported successfully!\n\nFile: {dlg.FileName}{jsonMsg}\nFrames: {result.FrameCount} ({result.Columns}×{result.Rows})\nFrame Size: {result.ActualFrameWidth}×{result.ActualFrameHeight} px\nSheet Size: {result.SheetWidth}×{result.SheetHeight} px",
                "Export Complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to export spritesheet:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportGif_Click(object sender, RoutedEventArgs e)
    {
        ReadSettingsFromUi();
        if (ClipCombo.SelectedItem is not AnimationClip clip) return;

        var dlg = new SaveFileDialog
        {
            Title = "Export Animated GIF",
            Filter = "Animated GIF (*.gif)|*.gif",
            FileName = $"{_project.Name}_{clip.Name}.gif".Replace(' ', '_')
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            var frames = SpritesheetExporter.RenderIndividualFrames(_project, clip, _project.ExportSettings);
            GifExporter.SaveAnimatedGif(frames, _project.ExportSettings.ExportFps, clip.Loop, dlg.FileName);
            MessageBox.Show($"Animated GIF exported!\n\nFile: {dlg.FileName}\nFrames: {frames.Count} @ {_project.ExportSettings.ExportFps} FPS",
                "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to export GIF:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportPngSequence_Click(object sender, RoutedEventArgs e)
    {
        ReadSettingsFromUi();
        if (ClipCombo.SelectedItem is not AnimationClip clip) return;

        var dlg = new OpenFolderDialog { Title = "Select Output Folder for PNG Frame Sequence" };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var frames = SpritesheetExporter.RenderIndividualFrames(_project, clip, _project.ExportSettings);
            string baseName = $"{_project.Name}_{clip.Name}".Replace(' ', '_');
            for (int i = 0; i < frames.Count; i++)
            {
                string path = System.IO.Path.Combine(dlg.FolderName, $"{baseName}_{i:D3}.png");
                SpritesheetExporter.SavePng(frames[i], path);
            }
            MessageBox.Show($"Exported {frames.Count} individual PNG frames to:\n{dlg.FolderName}",
                "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to export PNG frames:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BatchExportAll_Click(object sender, RoutedEventArgs e)
    {
        ReadSettingsFromUi();
        if (_project.Animations.Count == 0) return;

        var dlg = new OpenFolderDialog { Title = "Select Output Folder for Batch Export (All Clips)" };
        if (dlg.ShowDialog() != true) return;

        try
        {
            bool saveJson = ExportJsonAtlasCheck.IsChecked == true;
            string suffix = _project.ExportSettings.PixelArt.Enabled ? "pixelart" : "spritesheet";

            foreach (var clip in _project.Animations)
            {
                string baseName = $"{_project.Name}_{clip.Name}_{suffix}".Replace(' ', '_');
                string pngPath = System.IO.Path.Combine(dlg.FolderName, baseName + ".png");
                var result = SpritesheetExporter.RenderSpritesheet(_project, clip, _project.ExportSettings, drawFrameGuides: false);
                SpritesheetExporter.SavePng(result.Bitmap, pngPath);

                if (saveJson)
                {
                    string jsonPath = System.IO.Path.Combine(dlg.FolderName, baseName + ".json");
                    SpritesheetExporter.SaveJsonAtlas(result, clip, _project.ExportSettings, pngPath, jsonPath);
                }
            }

            MessageBox.Show($"Batch exported {_project.Animations.Count} animation clip(s) to:\n{dlg.FolderName}",
                "Batch Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Batch export failed:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
