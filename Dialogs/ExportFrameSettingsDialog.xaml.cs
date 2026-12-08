using System.Windows;
using System.Windows.Controls;
using BoneAnim2D.Engine;
using BoneAnim2D.Models;

namespace BoneAnim2D.Dialogs;

public partial class ExportFrameSettingsDialog : Window
{
    private readonly ProjectData _project;
    private readonly AnimationClip? _activeClip;
    private bool _initializing = true;

    public event Action<bool>? SettingsChanged;

    public ExportFrameSettingsDialog(ProjectData project, AnimationClip? activeClip, bool showFrameBox)
    {
        InitializeComponent();
        _project = project;
        _activeClip = activeClip;

        FitModeCombo.ItemsSource = Enum.GetValues<ExportFitMode>();

        var s = _project.ExportSettings;
        WidthSpinner.SetValueSilent(s.FrameWidth);
        HeightSpinner.SetValueSilent(s.FrameHeight);
        FitModeCombo.SelectedItem = s.FitMode;
        CamXSpinner.SetValueSilent(s.CameraX);
        CamYSpinner.SetValueSilent(s.CameraY);
        ZoomSpinner.SetValueSilent(s.Zoom);
        CharOffXSpinner.SetValueSilent(s.CharacterOffsetX);
        CharOffYSpinner.SetValueSilent(s.CharacterOffsetY);
        ShowFrameCheck.IsChecked = showFrameBox;

        _initializing = false;
    }

    private void ApplyAndNotify()
    {
        if (_initializing) return;
        var s = _project.ExportSettings;
        s.FrameWidth = Math.Clamp((int)Math.Round(WidthSpinner.Value), 16, 2048);
        s.FrameHeight = Math.Clamp((int)Math.Round(HeightSpinner.Value), 16, 2048);
        if (FitModeCombo.SelectedItem is ExportFitMode fm) s.FitMode = fm;
        s.AutoFit = s.FitMode == ExportFitMode.ScaleToFit;
        s.CameraX = CamXSpinner.Value;
        s.CameraY = CamYSpinner.Value;
        s.Zoom = Math.Clamp(ZoomSpinner.Value, 0.05, 10.0);
        s.CharacterOffsetX = CharOffXSpinner.Value;
        s.CharacterOffsetY = CharOffYSpinner.Value;

        SettingsChanged?.Invoke(ShowFrameCheck.IsChecked == true);
    }

    private void Spinner_ValueChanged(double _) => ApplyAndNotify();
    private void Combo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyAndNotify();
    private void ShowFrameCheck_Changed(object sender, RoutedEventArgs e) => ApplyAndNotify();

    private void CenterOnCharacter_Click(object sender, RoutedEventArgs e)
    {
        var clip = _activeClip ?? _project.Animations.FirstOrDefault();
        if (clip == null) return;

        var times = SpritesheetExporter.GetSampleTimes(clip, _project.ExportSettings.ExportFps);
        var b = SpritesheetExporter.ComputeAnimationBounds(_project, clip, times);

        _initializing = true;
        CamXSpinner.SetValueSilent(Math.Round(b.X + b.Width / 2.0, 1));
        CamYSpinner.SetValueSilent(Math.Round(b.Y + b.Height / 2.0, 1));
        CharOffXSpinner.SetValueSilent(0);
        CharOffYSpinner.SetValueSilent(0);
        _initializing = false;
        ApplyAndNotify();
    }

    private void ResetScale_Click(object sender, RoutedEventArgs e)
    {
        _initializing = true;
        ZoomSpinner.SetValueSilent(1.0);
        _initializing = false;
        ApplyAndNotify();
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
