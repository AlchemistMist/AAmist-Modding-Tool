// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace MistModules.Simulator.Layout;

public partial class SimulatorNumber : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double),
        typeof(SimulatorNumber), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, Changed));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(SimulatorNumber), new PropertyMetadata(0d));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(SimulatorNumber), new PropertyMetadata(10000d));
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(SimulatorNumber), new PropertyMetadata(""));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public bool IsValid { get; private set; } = true;
    public event EventHandler? ValueEdited;
    private bool _setting, _typing;

    public SimulatorNumber()
    {
        InitializeComponent();
        RefreshText();
    }
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var input = (SimulatorNumber)sender;
        input.IsValid = double.IsFinite(input.Value) && input.Value >= input.Minimum && input.Value <= input.Maximum;
        if (!input._typing) input.RefreshText();
        input.ValueEdited?.Invoke(input, EventArgs.Empty);
    }
    private void RefreshText()
    {
        if (AmountBox is null) return;
        _setting = true;
        AmountBox.Text = Value.ToString("0.###", CultureInfo.InvariantCulture);
        _setting = false;
    }
    private void Amount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_setting) return;
        IsValid = double.TryParse(AmountBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) && value >= Minimum && value <= Maximum;
        AmountBox.ToolTip = IsValid ? null : UiText.Format("Simulator.NumberRangeHintFormat", Minimum, Maximum);
        if (IsValid)
        {
            _typing = true;
            SetCurrentValue(ValueProperty, value);
            _typing = false;
        }
        ValueEdited?.Invoke(this, EventArgs.Empty);
    }
}
