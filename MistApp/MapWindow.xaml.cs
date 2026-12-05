// Author: AAmistAI
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AvalonDock.Layout;
using MistApp.Shell;
using MistCore;
using MistCore.Localisation;
using MistCore.DataWindow;
using MistModules.Contracts;

namespace MistApp;

/// <summary>Module launcher, instance tabs, mode bars and module-owned map content.</summary>
public partial class MapWindow : Window
{
    private readonly ModuleRegistry _modules;
    private readonly MapWindowContentRegistry _registry;
    private readonly InstanceTracker _instances = new();
    private readonly Dictionary<string, LayoutDocument> _documents = new();

    public MapWindow(ModuleRegistry modules, MapWindowContentRegistry registry)
    {
        InitializeComponent();
        _modules = modules;
        _registry = registry;
        var descriptors = modules.All.Where(m => m.UsesMap && m.MapWindow != null)
            .Select(m => (m.ModuleId, Descriptor: new DataWindowDescriptor(m.MapWindow!.DisplayName,
                m.MapWindow.SingleInstance, m.MapWindow.Modes, m.MapWindow.Group, m.MapWindow.SortOrder)));
        foreach (var entry in ModuleBarBuilder.Build(descriptors))
        {
            if (entry == null)
            {
                var divider = new Border { Width = 1, Margin = new Thickness(8, 2, 8, 2) };
                divider.SetResourceReference(Border.BackgroundProperty, "Theme.BorderSubtle");
                ModuleBarPanel.Children.Add(divider);
                continue;
            }
            var id = entry.ModuleId;
            var button = new Button { Content = ShellLabels.ModuleTitle(id, entry.DisplayName), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 2, 0) };
            AutomationProperties.SetAutomationId(button, $"MapModuleBar_{id}");
            button.Click += (_, _) => OpenOrFocusInstance(id);
            ModuleBarPanel.Children.Add(button);
        }
        Closing += (_, args) => args.Cancel = _documents.Values.Select(d => d.Content).OfType<MapModuleModeHost>().Any(host => !host.CanClose());
        Closed += (_, _) =>
        {
            foreach (var host in _documents.Values.Select(d => d.Content).OfType<IDisposable>()) host.Dispose();
            _documents.Clear();
            _instances.CloseAll();
        };
    }

    public void OpenOrFocusInstance(string moduleId)
    {
        var module = _modules.GetById(moduleId);
        if (module is not { UsesMap: true, MapWindow: { } descriptor })
        {
            StatusText.Text = UiText.Format("Shell.ModuleHasNoMapWorkspaceStatus", moduleId);
            return;
        }
        var registration = _registry.Get(moduleId);
        if (registration == null)
        {
            StatusText.Text = UiText.Format("Shell.MapWorkspaceRegistrationMissingStatus", ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName));
            return;
        }
        var pane = DockManager.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
        if (pane == null) return;
        var (result, instance) = _instances.Open(moduleId, ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName), descriptor.SingleInstance);
        if (result == InstanceTracker.OpenResult.FocusExisting)
        {
            if (_documents.TryGetValue(instance.InstanceId, out var existing)) { existing.IsSelected = true; existing.IsActive = true; }
            return;
        }
        MapModuleModeHost host;
        try { host = new(descriptor, registration); }
        catch (Exception ex)
        {
            _instances.Close(instance.InstanceId);
            StatusText.Text = UiText.Format("Shell.OpenMapWorkspaceFailedStatus", ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName), ex.Message);
            return;
        }
        var doc = new LayoutDocument { Title = instance.Title, ContentId = $"map_{instance.InstanceId}", Content = host };
        doc.Closing += (_, args) => args.Cancel = !host.CanClose();
        doc.Closed += (_, _) => { host.Dispose(); _documents.Remove(instance.InstanceId); _instances.Close(instance.InstanceId); };
        _documents.Add(instance.InstanceId, doc);
        pane.Children.Add(doc);
        doc.IsSelected = true;
        doc.IsActive = true;
        StatusText.Text = UiText.Format("Shell.WorkspaceOpenedStatus", instance.Title);
    }
}
