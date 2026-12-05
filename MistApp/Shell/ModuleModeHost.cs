// Author: AAmistAI
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MistModules.Contracts;
using MistApp.Localisation;
using SharedText = MistCore.Localisation.UiText;

namespace MistApp.Shell;

/// <summary>Each module instance owns its modes and preserves their separate workspaces.</summary>
public sealed class ModuleModeHost : UserControl, IDataWindowSessionContent, IEntityNavigationContent
{
    private readonly DataWindowContentRegistration _registration;
    private readonly Dictionary<string, FrameworkElement> _views = new();
    private readonly Dictionary<string, Button> _buttons = new();
    private readonly Dictionary<string, string> _pendingStates = new();
    private readonly ContentControl _content = new();
    private string _active = "";
    public FrameworkElement ActiveContent => (FrameworkElement)_content.Content;
    /// <summary>Read an existing sibling workspace without changing modes or creating another session.</summary>
    public FrameworkElement? GetCreatedModeContent(string name) => _views.GetValueOrDefault(name);
    public bool IsBusy => _views.Values.OfType<IDataWindowSessionContent>().Any(c => c.IsBusy);
    public ModuleModeHost(DataWindowDescriptor descriptor, DataWindowContentRegistration registration)
    {
        _registration = registration;
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(8, 5, 8, 5) };
        DockPanel.SetDock(bar, Dock.Top);
        bar.Children.Add(new TextBlock { Text = UiText.Get("Mode"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        foreach (var mode in descriptor.Modes)
        {
            var name = mode.Name;
            var button = new Button { Content = ShellLabels.ModeLabel(name), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (_, _) => Switch(name);
            _buttons.Add(name, button); bar.Children.Add(button);
        }
        root.Children.Add(bar); root.Children.Add(_content); Content = root;
        Switch(descriptor.Modes.First().Name);
    }
    private void Switch(string name)
    {
        if (!_buttons.ContainsKey(name) || name == _active) return;
        // Drafts stay with their mode, so switching never discards work.
        if (!_views.TryGetValue(name, out var view))
        {
            var factory = _registration.GetMode(name) ?? throw new InvalidOperationException(SharedText.Format("Shell.MissingModeStatus", ShellLabels.ModeLabel(name)));
            view = factory.ViewFactory(); _views.Add(name, view);
        }
        if (_pendingStates.Remove(name, out var state) && view is IDataWindowSessionContent session) session.RestoreState(state);
        _active = name; _content.Content = view;
        foreach (var (key, button) in _buttons)
            button.SetResourceReference(BackgroundProperty, key == name ? "Theme.SelectionBackground" : "Theme.ControlBackground");
    }
    public string CaptureState()
    {
        var states = _views.Where(p => p.Value is IDataWindowSessionContent)
            .ToDictionary(p => p.Key, p => ((IDataWindowSessionContent)p.Value).CaptureState());
        foreach (var pending in _pendingStates) states[pending.Key] = pending.Value;
        return JsonSerializer.Serialize(new ModeState(_active, states));
    }
    public void RestoreState(string state)
    {
        // Single-mode modules used to save their content directly.
        using var json = JsonDocument.Parse(state);
        if (!json.RootElement.TryGetProperty("ModeStates", out _))
        {
            if (_content.Content is IDataWindowSessionContent old) old.RestoreState(state);
            return;
        }
        var saved = JsonSerializer.Deserialize<ModeState>(state)!;
        foreach (var (name, contentState) in saved.ModeStates)
        {
            if (!_buttons.ContainsKey(name)) continue;
            if (_views.TryGetValue(name, out var view) && name == saved.Active)
            {
                if (view is IDataWindowSessionContent content) content.RestoreState(contentState);
            }
            else _pendingStates[name] = contentState;
        }
        Switch(saved.Active);
    }
    public bool CanClose() => _views.Values.OfType<IDataWindowSessionContent>().All(c => c.CanClose());
    public async Task NavigateToAsync(long id)
    {
        if (_buttons.ContainsKey("Browse")) Switch("Browse");
        if (ActiveContent is IEntityNavigationContent navigation) await navigation.NavigateToAsync(id);
        else throw new InvalidOperationException(SharedText.Get("Shell.ModeDefinitionNavigationNotSupportedStatus"));
    }
    public sealed record ModeState(string Active, Dictionary<string, string> ModeStates);
}
