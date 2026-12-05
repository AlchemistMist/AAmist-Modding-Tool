// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using MistModules.Contracts;
using MistCore.Localisation;

namespace MistApp.Shell;

/// <summary>Keeps each map mode's viewport alive until its instance closes.</summary>
public sealed class MapModuleModeHost : UserControl, IDisposable
{
    private readonly MapWindowContentRegistration _registration;
    private readonly Dictionary<string, FrameworkElement> _views = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ContentControl _content = new();
    private bool _disposed;
    public FrameworkElement? ActiveContent => _content.Content as FrameworkElement;

    public MapModuleModeHost(MapWindowDescriptor descriptor, MapWindowContentRegistration registration)
    {
        _registration = registration;
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(8, 5, 8, 5) };
        DockPanel.SetDock(bar, Dock.Top);
        bar.Children.Add(new TextBlock { Text = MistApp.Localisation.UiText.Get("Mode"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        foreach (var mode in descriptor.Modes)
        {
            var name = mode.Name;
            var button = new Button { Content = ShellLabels.ModeLabel(name), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (_, _) => Switch(name);
            _buttons.Add(name, button);
            bar.Children.Add(button);
        }
        root.Children.Add(bar);
        root.Children.Add(_content);
        Content = root;
        if (descriptor.Modes.FirstOrDefault() is { } first) Switch(first.Name);
        else _content.Content = new TextBlock { Text = UiText.Get("Shell.ModuleHasNoMapModesPlaceholder"), Margin = new Thickness(24) };
    }

    public void Switch(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_buttons.ContainsKey(name)) return;
        if (!_views.TryGetValue(name, out var view))
        {
            try
            {
                var factory = _registration.GetMode(name) ?? throw new InvalidOperationException(UiText.Format("Shell.MissingMapModeRegistration", ShellLabels.ModeLabel(name)));
                view = factory.ViewFactory() ?? throw new InvalidOperationException(UiText.Get("Shell.MapFactoryReturnedNoContent"));
                _views.Add(name, view);
            }
            catch (Exception ex)
            {
                _content.Content = new TextBlock { Text = UiText.Format("Shell.OpenMapModeFailedStatus", ex.Message), Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap };
                return;
            }
        }
        _content.Content = view;
        foreach (var (key, button) in _buttons)
            button.SetResourceReference(BackgroundProperty, string.Equals(key, name, StringComparison.OrdinalIgnoreCase) ? "Theme.SelectionBackground" : "Theme.ControlBackground");
    }

    public bool CanClose() => _views.Values.OfType<IDataWindowSessionContent>().All(view => view.CanClose());
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _content.Content = null;
        foreach (var view in _views.Values.OfType<IDisposable>().Distinct())
        {
            try { view.Dispose(); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"Map content disposal failed: {ex.Message}"); }
        }
        _views.Clear();
    }
}
