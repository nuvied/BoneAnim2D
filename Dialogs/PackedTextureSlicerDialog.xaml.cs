using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using BoneAnim2D.Controls;
using BoneAnim2D.Models;

namespace BoneAnim2D.Dialogs;

public partial class PackedTextureSlicerDialog : Window
{
    private record BoneOption(string? BoneId, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private readonly ProjectData _project;
    private bool _suppressEvents = true;

    // Remember last loaded packed texture during the session for convenience
    private static BitmapSource? _lastTexture;
    private static string? _lastTextureName;

    public event Action<SpriteAttachment, bool>? PieceAttached;

    public PackedTextureSlicerDialog(ProjectData project, string? initialBoneId)
    {
        InitializeComponent();
        _project = project;

        // Populate bone dropdown
        var options = new List<BoneOption> { new(null, "(Unattached)") };
        foreach (var bone in _project.Bones)
            options.Add(new BoneOption(bone.Id, bone.Name));
        TargetBoneCombo.ItemsSource = options;
        TargetBoneCombo.SelectedItem = options.FirstOrDefault(o => o.BoneId == initialBoneId) ?? options[0];

        UpdateDefaultPieceName();

        SlicerCanvas.SelectionChanged += OnCanvasSelectionChanged;

        if (_lastTexture != null)
        {
            SetLoadedTexture(_lastTexture, _lastTextureName ?? "Packed Texture");
        }

        _suppressEvents = false;
        UpdateAttachControlsState();
    }

    private void LoadTexture_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Load Packed Texture / Sprite Sheet",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(dlg.FileName, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            // Convert to Bgra32 for reliable alpha inspection & cropping
            var formatted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            formatted.Freeze();

            _lastTexture = formatted;
            _lastTextureName = Path.GetFileName(dlg.FileName);
            SlicerCanvas.ExistingRegions.Clear();
            SetLoadedTexture(formatted, _lastTextureName);
            FeedbackText.Text = string.Empty;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load texture:\n{ex.Message}", "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetLoadedTexture(BitmapSource tex, string name)
    {
        SlicerCanvas.SetTexture(tex);
        TextureInfoText.Text = $"{name}  ({tex.PixelWidth} × {tex.PixelHeight} px)";
        UpdateSelectionUi(Int32Rect.Empty);
    }

    private void FitView_Click(object sender, RoutedEventArgs e)
    {
        SlicerCanvas.FitToView();
    }

    private void OnCanvasSelectionChanged(Int32Rect rect)
    {
        UpdateSelectionUi(rect);
    }

    private void UpdateSelectionUi(Int32Rect rect)
    {
        _suppressEvents = true;
        RectXBox.Text = rect.X.ToString();
        RectYBox.Text = rect.Y.ToString();
        RectWBox.Text = rect.Width.ToString();
        RectHBox.Text = rect.Height.ToString();
        _suppressEvents = false;

        if (SlicerCanvas.Texture != null && rect.Width > 0 && rect.Height > 0 &&
            rect.X >= 0 && rect.Y >= 0 &&
            rect.X + rect.Width <= SlicerCanvas.Texture.PixelWidth &&
            rect.Y + rect.Height <= SlicerCanvas.Texture.PixelHeight)
        {
            var cropped = new CroppedBitmap(SlicerCanvas.Texture, rect);
            CropPreviewImage.Source = cropped;
        }
        else
        {
            CropPreviewImage.Source = null;
        }

        UpdateAttachControlsState();
    }

    private void UpdateAttachControlsState()
    {
        bool valid = SlicerCanvas.Texture != null &&
                     SlicerCanvas.Selection.Width > 0 &&
                     SlicerCanvas.Selection.Height > 0;
        AttachBtn.IsEnabled = valid;
        AutoTrimBtn.IsEnabled = valid;
    }

    private void RectBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyRectFromBoxes();
        }
    }

    private void RectBox_Edited(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        ApplyRectFromBoxes();
    }

    private void ApplyRectFromBoxes()
    {
        var tex = SlicerCanvas.Texture;
        if (tex == null) return;

        if (!int.TryParse(RectXBox.Text, out int x)) x = SlicerCanvas.Selection.X;
        if (!int.TryParse(RectYBox.Text, out int y)) y = SlicerCanvas.Selection.Y;
        if (!int.TryParse(RectWBox.Text, out int w)) w = SlicerCanvas.Selection.Width;
        if (!int.TryParse(RectHBox.Text, out int h)) h = SlicerCanvas.Selection.Height;

        x = Math.Clamp(x, 0, Math.Max(0, tex.PixelWidth - 1));
        y = Math.Clamp(y, 0, Math.Max(0, tex.PixelHeight - 1));
        w = Math.Clamp(w, 0, tex.PixelWidth - x);
        h = Math.Clamp(h, 0, tex.PixelHeight - y);

        var rect = new Int32Rect(x, y, w, h);
        SlicerCanvas.Selection = rect;
        SlicerCanvas.Refresh();
        UpdateSelectionUi(rect);
    }

    private void AutoTrim_Click(object sender, RoutedEventArgs e)
    {
        var tex = SlicerCanvas.Texture;
        var sel = SlicerCanvas.Selection;
        if (tex == null || sel.Width <= 0 || sel.Height <= 0) return;

        int stride = sel.Width * 4;
        byte[] pixels = new byte[stride * sel.Height];
        tex.CopyPixels(sel, pixels, stride, 0);

        int minX = sel.Width, minY = sel.Height, maxX = -1, maxY = -1;
        for (int py = 0; py < sel.Height; py++)
        {
            int rowOff = py * stride;
            for (int px = 0; px < sel.Width; px++)
            {
                byte alpha = pixels[rowOff + px * 4 + 3];
                if (alpha > 4)
                {
                    if (px < minX) minX = px;
                    if (py < minY) minY = py;
                    if (px > maxX) maxX = px;
                    if (py > maxY) maxY = py;
                }
            }
        }

        if (maxX >= minX && maxY >= minY)
        {
            var trimmed = new Int32Rect(sel.X + minX, sel.Y + minY, maxX - minX + 1, maxY - minY + 1);
            SlicerCanvas.Selection = trimmed;
            SlicerCanvas.Refresh();
            UpdateSelectionUi(trimmed);
            FeedbackText.Text = $"Trimmed to {trimmed.Width} × {trimmed.Height} px.";
        }
        else
        {
            FeedbackText.Text = "Selection is completely transparent.";
        }
    }

    private void TargetBoneCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        UpdateDefaultPieceName();
    }

    private void UpdateDefaultPieceName()
    {
        if (TargetBoneCombo.SelectedItem is BoneOption opt && !string.IsNullOrEmpty(opt.BoneId))
            PieceNameBox.Text = $"{opt.DisplayName}.png";
        else
            PieceNameBox.Text = $"Piece_{_project.Sprites.Count + 1}.png";
    }

    private void AttachPiece_Click(object sender, RoutedEventArgs e)
    {
        var tex = SlicerCanvas.Texture;
        var sel = SlicerCanvas.Selection;
        if (tex == null || sel.Width <= 0 || sel.Height <= 0) return;

        try
        {
            var cropped = new CroppedBitmap(tex, sel);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(cropped));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            string base64 = Convert.ToBase64String(ms.ToArray());

            var selectedBone = TargetBoneCombo.SelectedItem as BoneOption;
            string pieceName = string.IsNullOrWhiteSpace(PieceNameBox.Text)
                ? $"Piece_{_project.Sprites.Count + 1}.png"
                : PieceNameBox.Text.Trim();

            int maxZ = _project.Sprites.Count > 0 ? _project.Sprites.Max(s => s.ZOrder) : 0;

            var attachment = new SpriteAttachment
            {
                Name = pieceName,
                BoneId = selectedBone?.BoneId,
                ImageBase64 = base64,
                OffsetX = 0,
                OffsetY = 0,
                PivotX = 0.5,
                PivotY = 0.5,
                ZOrder = maxZ + 1,
                Visible = true
            };

            bool replaceExisting = ReplaceExistingCheck.IsChecked == true;
            PieceAttached?.Invoke(attachment, replaceExisting);

            string boneLabel = selectedBone?.BoneId != null ? selectedBone.DisplayName : "Unattached";
            SlicerCanvas.ExistingRegions.Add(new SlicedRegionOverlay(sel, $"{pieceName} → {boneLabel}"));
            SlicerCanvas.Refresh();

            FeedbackText.Text = $"Attached '{pieceName}' ({sel.Width}×{sel.Height}) to {boneLabel}.";
            UpdateDefaultPieceName();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to crop and attach piece:\n{ex.Message}", "Slice Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
