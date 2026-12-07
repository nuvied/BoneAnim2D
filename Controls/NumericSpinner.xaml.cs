using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BoneAnim2D.Controls;

public partial class NumericSpinner : UserControl
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(NumericSpinner),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValuePropertyChanged));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(nameof(Step), typeof(double), typeof(NumericSpinner), new PropertyMetadata(1.0));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(NumericSpinner), new PropertyMetadata(-100000.0));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(NumericSpinner), new PropertyMetadata(100000.0));

    public static readonly DependencyProperty DecimalsProperty =
        DependencyProperty.Register(nameof(Decimals), typeof(int), typeof(NumericSpinner), new PropertyMetadata(2));

    public static readonly DependencyProperty ShowSliderProperty =
        DependencyProperty.Register(nameof(ShowSlider), typeof(bool), typeof(NumericSpinner),
            new PropertyMetadata(false, OnSliderPropsChanged));

    public static readonly DependencyProperty SliderMinProperty =
        DependencyProperty.Register(nameof(SliderMin), typeof(double), typeof(NumericSpinner),
            new PropertyMetadata(-180.0, OnSliderPropsChanged));

    public static readonly DependencyProperty SliderMaxProperty =
        DependencyProperty.Register(nameof(SliderMax), typeof(double), typeof(NumericSpinner),
            new PropertyMetadata(180.0, OnSliderPropsChanged));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public int Decimals
    {
        get => (int)GetValue(DecimalsProperty);
        set => SetValue(DecimalsProperty, value);
    }

    public bool ShowSlider
    {
        get => (bool)GetValue(ShowSliderProperty);
        set => SetValue(ShowSliderProperty, value);
    }

    public double SliderMin
    {
        get => (double)GetValue(SliderMinProperty);
        set => SetValue(SliderMinProperty, value);
    }

    public double SliderMax
    {
        get => (double)GetValue(SliderMaxProperty);
        set => SetValue(SliderMaxProperty, value);
    }

    /// <summary>
    /// Fired once at the start of a continuous slider drag so callers can record a single Undo checkpoint.
    /// </summary>
    public event Action? SliderDragStarted;

    /// <summary>
    /// Fired whenever the user changes the value. True while dragging the slider continuously.
    /// </summary>
    public event Action<double>? ValueChanged;

    public bool IsDraggingSlider { get; private set; }

    private bool _internalUpdate;

    public NumericSpinner()
    {
        InitializeComponent();
        SyncSliderConfig();
        UpdateVisuals();
    }

    /// <summary>
    /// Sets the displayed value programmatically without firing ValueChanged.
    /// </summary>
    public void SetValueSilent(double val)
    {
        _internalUpdate = true;
        Value = Math.Clamp(Math.Round(val, Decimals), Minimum, Maximum);
        UpdateVisuals();
        _internalUpdate = false;
    }

    private static void OnValuePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NumericSpinner spinner)
            spinner.UpdateVisuals();
    }

    private static void OnSliderPropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NumericSpinner spinner)
            spinner.SyncSliderConfig();
    }

    private void SyncSliderConfig()
    {
        if (ValueSlider == null) return;
        _internalUpdate = true;
        ValueSlider.Visibility = ShowSlider ? Visibility.Visible : Visibility.Collapsed;
        ValueSlider.Minimum = SliderMin;
        ValueSlider.Maximum = SliderMax;
        ValueSlider.SmallChange = Step;
        ValueSlider.LargeChange = Step * 5.0;
        ValueSlider.Value = Math.Clamp(Value, SliderMin, SliderMax);
        _internalUpdate = false;
    }

    private void UpdateVisuals()
    {
        if (InputBox != null)
        {
            string fmt = Decimals <= 0 ? "0" : "0." + new string('#', Decimals);
            InputBox.Text = Value.ToString(fmt, CultureInfo.InvariantCulture);
        }

        if (ValueSlider != null && ShowSlider)
        {
            bool prev = _internalUpdate;
            _internalUpdate = true;
            ValueSlider.Value = Math.Clamp(Value, ValueSlider.Minimum, ValueSlider.Maximum);
            _internalUpdate = prev;
        }
    }

    private void CommitValue(double newVal)
    {
        double clamped = Math.Clamp(Math.Round(newVal, Decimals), Minimum, Maximum);
        bool changed = Math.Abs(clamped - Value) > 1e-6;
        Value = clamped;
        UpdateVisuals();
        if (changed && !_internalUpdate)
        {
            ValueChanged?.Invoke(clamped);
        }
    }

    private void Nudge(int direction)
    {
        double mult = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10.0 :
                      Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? 0.1 : 1.0;
        CommitValue(Value + direction * Step * mult);
    }

    private void UpBtn_Click(object sender, RoutedEventArgs e) => Nudge(+1);
    private void DownBtn_Click(object sender, RoutedEventArgs e) => Nudge(-1);

    private void InputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(InputBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            CommitValue(parsed);
        else
            UpdateVisuals();
    }

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (double.TryParse(InputBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                CommitValue(parsed);
            else
                UpdateVisuals();
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            Nudge(+1);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            Nudge(-1);
            e.Handled = true;
        }
    }

    private void Control_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!IsEnabled) return;
        Nudge(e.Delta > 0 ? +1 : -1);
        e.Handled = true;
    }

    private void ValueSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsDraggingSlider)
        {
            IsDraggingSlider = true;
            SliderDragStarted?.Invoke();
        }
    }

    private void ValueSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        IsDraggingSlider = false;
    }

    private void ValueSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_internalUpdate || !ShowSlider) return;
        CommitValue(e.NewValue);
    }
}
