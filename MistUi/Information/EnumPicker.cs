// Author: AAmistAI
using System.Windows.Controls;
using System.Windows;
using MistCore.Localisation;
using MistModules.Contracts;

namespace MistUi.Information;

/// <summary>Reusable enum editor for custom module layouts. Displays labels and binds the stored numeric ID.</summary>
public sealed class EnumPicker : ComboBox
{
    private bool _synchronizing;
    public static readonly DependencyProperty OptionsProperty = DependencyProperty.Register(nameof(Options), typeof(IEnumerable<EnumOption>), typeof(EnumPicker),
        new PropertyMetadata(null, (target, _) => ((EnumPicker)target).Refresh()));
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(string), typeof(EnumPicker),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (target, _) => ((EnumPicker)target).Refresh()));
    public IEnumerable<EnumOption>? Options { get => (IEnumerable<EnumOption>?)GetValue(OptionsProperty); set => SetValue(OptionsProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public EnumPicker()
    {
        DisplayMemberPath = nameof(EnumOption.Label);
        Loaded += (_, _) =>
        {
            // Respect a layout's explicit style and visibility triggers.
            if (Style is null) SetResourceReference(StyleProperty, typeof(ComboBox));
        };
        SelectionChanged += (_, _) =>
        {
            if (!_synchronizing && SelectedItem is EnumOption option)
                SetCurrentValue(ValueProperty, option.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        };
    }
    private void Refresh()
    {
        if (_synchronizing) return;
        _synchronizing = true;
        try
        {
            var options = Options?.ToList() ?? [];
            var hasId = long.TryParse(Value, out var id);
            if (hasId && options.All(o => o.Id != id)) options.Add(new(id, UiText.Get("Entities.UnknownEnumValueRetainedLabel")));
            ItemsSource = options; SelectedItem = hasId ? options.First(o => o.Id == id) : null;
        }
        finally { _synchronizing = false; }
    }
}
