// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;

namespace MistUi.Information;

/// <summary>Use from XAML (FieldHelp.Text) or code (Apply) in any module.</summary>
public static class FieldHelp
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(FieldHelp),
        new PropertyMetadata(null, (target, args) => Apply(target, args.NewValue as string)));
    public static void SetText(DependencyObject target, string? value) => target.SetValue(TextProperty, value);
    public static string? GetText(DependencyObject target) => target.GetValue(TextProperty) as string;
    public static void Apply(DependencyObject target, string? text)
    {
        ToolTipService.SetToolTip(target, string.IsNullOrWhiteSpace(text) ? null : text);
        ToolTipService.SetShowOnDisabled(target, true);
        ToolTipService.SetInitialShowDelay(target, 350);
        ToolTipService.SetShowDuration(target, 30000);
    }
}
