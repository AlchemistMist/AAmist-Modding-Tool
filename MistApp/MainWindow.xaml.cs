// Author: AAmistAI

using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock.Layout;
using MistApp.Shell;
using MistApp.Localisation;
using SharedText = MistCore.Localisation.UiText;
using MistCore.Db.App;
using MistCore;
using MistCore.DataWindow;
using MistCore.Db.Game;
using MistCore.Tools;
using MistModules.Contracts;

namespace MistApp;

public partial class MainWindow : Window
{
    private readonly ToolCatalog _catalog;
    private readonly GameDatabase _gameDb;
    private readonly ModuleRegistry _modules;
    private readonly DataWindowContentRegistry _contentRegistry;
    private readonly MapWindowContentRegistry _mapContentRegistry;
    private MapWindow? _mapWindow;
    private readonly InstanceTracker _instanceTracker = new();
    private readonly Dictionary<string, LayoutDocument> _instanceDocs = new();

    public MainWindow(
        ToolCatalog catalog,
        GameDatabase gameDb,
        Router router,
        ModuleRegistry modules,
        DataWindowContentRegistry contentRegistry,
        string? sessionPath = null,
        MapWindowContentRegistry? mapContentRegistry = null,
        AppDatabase? appDatabase = null)
    {
        InitializeComponent();

        _catalog = catalog;
        _gameDb = gameDb;
        _modules = modules;
        _contentRegistry = contentRegistry;
        _mapContentRegistry = mapContentRegistry ?? new MapWindowContentRegistry();
        _sessionPath = sessionPath ?? System.IO.Path.Combine(BootPaths.ExeDir, "session.json");

        BuildMenu();
        if (appDatabase is not null) AddSettingsMenu(appDatabase);
        PopulateModuleBar();
        UpdateStatus(gameDb);
        InitializeSession();

        router.Handle<EquipmentRenderProgress>(progress => Dispatcher.Invoke(() => UpdateRenderProgress(progress)));
        router.Handle<GameDbChanged>(_ => Dispatcher.Invoke(() => UpdateStatus(_gameDb)));
        router.Handle<OpenDataWindowRequest>(req => Dispatcher.Invoke(() => OpenOrFocusInstance(req.ModuleId)));
        router.Handle<OpenEntityEditorRequest>(req => Dispatcher.Invoke(() => OpenEntityEditor(req)));
    }

    // ------------------------------------------------------------------
    // Menu
    // ------------------------------------------------------------------

    /// <summary>
    /// Walk ToolCatalog.All and build nested menus from each tool's
    /// slash-delimited MenuPath. "A/B/C" becomes menu A, submenu B, leaf C.
    /// </summary>
    private void BuildMenu()
    {
        var windowsMenu = new MenuItem { Header = UiText.Get("Windows"), Tag = "Windows" };
        var mapMenu = new MenuItem { Header = UiText.Get("MapWindow") };
        AutomationProperties.SetAutomationId(mapMenu, "OpenMapWindow");
        mapMenu.Click += (_, _) => OpenMapWindow();
        windowsMenu.Items.Add(mapMenu);
        MainMenu.Items.Add(windowsMenu);

        var assetsMenu = new MenuItem { Header = UiText.Get("Assets"), Tag = "Assets" };
        var updateRelations = new MenuItem { Header = UiText.Get("UpdateRelations") };
        updateRelations.Click += UpdateAssetRelations_Click;
        assetsMenu.Items.Add(updateRelations);
        MainMenu.Items.Add(assetsMenu);

        foreach (var tool in _catalog.All)
        {
            var segments = tool.MenuPath.Split('/');
            ItemCollection target = MainMenu.Items;

            // Create or find parent menus for every segment except the leaf.
            for (int i = 0; i < segments.Length - 1; i++)
            {
                var existing = FindChildMenuItem(target, segments[i]);
                if (existing is not null)
                {
                    target = existing.Items;
                }
                else
                {
                    var parent = new MenuItem { Header = ShellLabels.ToolMenuSegment(segments[i]), Tag = segments[i] };
                    target.Add(parent);
                    target = parent.Items;
                }
            }

            // Leaf item - clicking opens a ToolDialog for this tool.
            var leaf = new MenuItem { Header = ShellLabels.ToolMenuSegment(segments[^1]) };
            var capturedTool = tool;
            leaf.Click += (_, _) => OpenToolDialog(capturedTool);
            target.Add(leaf);
        }
    }

    public void OpenMapWindow()
    {
        if (_mapWindow is null)
        {
            _mapWindow = new MapWindow(_modules, _mapContentRegistry) { Owner = this };
            _mapWindow.Closed += (_, _) => _mapWindow = null;
            _mapWindow.Show();
        }
        else
        {
            if (_mapWindow.WindowState == WindowState.Minimized)
                _mapWindow.WindowState = WindowState.Normal;
            _mapWindow.Activate();
        }
    }

    private void OpenMapWindow_Click(object sender, RoutedEventArgs e) => OpenMapWindow();

    private static MenuItem? FindChildMenuItem(ItemCollection items, string header)
    {
        foreach (var item in items)
        {
            if (item is MenuItem mi
                && string.Equals(mi.Tag as string, header, StringComparison.Ordinal))
            {
                return mi;
            }
        }
        return null;
    }

    private void OpenToolDialog(ITool tool)
    {
        var dialog = new Shell.ToolDialog(tool) { Owner = this };
        dialog.ShowDialog();
    }

    // ------------------------------------------------------------------
    // Module bar (PRD-003 T5)
    // ------------------------------------------------------------------

    /// <summary>
    /// Builds module bar buttons from registered modules with non-null
    /// DataWindow descriptors, grouped by Group with separators.
    /// </summary>
    private void PopulateModuleBar()
    {
        var entries = ModuleBarBuilder.Build(_modules.All);

        if (entries.Count == 0)
        {
            // Empty bar stays Collapsed (set in XAML).
            return;
        }

        ModuleBar.Visibility = Visibility.Visible;

        foreach (var entry in entries)
        {
            if (entry == null)
            {
                // Group separator
                var sep = new Border
                {
                    Width = 1,
                    Margin = new Thickness(8, 2, 8, 2),
                };
                sep.SetResourceReference(
                    Border.BackgroundProperty,
                    "Theme.BorderSubtle");
                ModuleBarPanel.Children.Add(sep);
                continue;
            }

            var btn = new Button
            {
                Content = ShellLabels.ModuleTitle(entry.ModuleId, entry.DisplayName),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 2, 0),
                FontSize = 12,
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = entry.ModuleId,
            };
            btn.SetResourceReference(Control.BackgroundProperty, "Theme.ModuleBarButtonBackground");
            btn.SetResourceReference(Control.BorderBrushProperty, "Theme.ModuleBarButtonBackground");
            btn.SetResourceReference(Control.ForegroundProperty, "Theme.TextDim");

            AutomationProperties.SetAutomationId(btn, $"ModuleBar_{entry.ModuleId}");

            btn.Click += ModuleBarButton_Click;
            ModuleBarPanel.Children.Add(btn);
        }
    }

    private void ModuleBarButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string moduleId)
            OpenOrFocusInstance(moduleId);
    }

    // ------------------------------------------------------------------
    // OpenOrFocusInstance (PRD-003 T5)
    // ------------------------------------------------------------------

    /// <summary>
    /// Opens a new data window instance tab, or focuses the existing one
    /// for single-instance modules. Module bar clicks and Router
    /// OpenDataWindowRequest both route here.
    /// </summary>
    public LayoutDocument? OpenOrFocusInstance(string moduleId)
    {
        var module = _modules.GetById(moduleId);
        if (module?.DataWindow == null)
        {
            StatusText.Text = SharedText.Format("Shell.ModuleHasNoDataWindowStatus", moduleId);
            return null;
        }

        var descriptor = module.DataWindow;
        _sessionStarted = true;
        RestoreSessionButton.IsEnabled = false;
        var (result, info) = _instanceTracker.Open(
            moduleId, ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName), descriptor.SingleInstance);

        if (result == InstanceTracker.OpenResult.FocusExisting)
        {
            if (_instanceDocs.TryGetValue(info.InstanceId, out var existingDoc)
                && IsInActiveLayout(existingDoc))
            {
                existingDoc.IsSelected = true;
                existingDoc.IsActive = true;
                return existingDoc;
            }
            return null;
        }

        // Create new instance
        var content = BuildInstanceContent(moduleId, descriptor);

        var doc = new LayoutDocument
        {
            Title = info.Title,
            Content = content,
            ContentId = info.InstanceId,
        };

        AutomationProperties.SetName(doc, info.Title);
        if (content is FrameworkElement fe)
            AutomationProperties.SetName(fe, info.Title);

        var capturedId = info.InstanceId;
        AttachContentCloseGuard(doc);
        doc.Closed += (_, _) =>
        {
            _instanceTracker.Close(capturedId);
            _instanceDocs.Remove(capturedId);
        };

        var pane = GetDocumentPane();
        if (pane == null) return null;

        pane.Children.Add(doc);
        doc.IsSelected = true;
        _instanceDocs[info.InstanceId] = doc;

        StatusText.Text = SharedText.Format("Shell.WorkspaceOpenedStatus", info.Title);
        return doc;
    }
    private async void OpenEntityEditor(OpenEntityEditorRequest request)
    {
        try
        {
            if (OpenOrFocusInstance(request.ModuleId)?.Content is IEntityNavigationContent navigation)
                await navigation.NavigateToAsync(request.Id);
            else StatusText.Text = SharedText.Get("Shell.DefinitionNavigationNotSupportedStatus");
        }
        catch (Exception ex) { StatusText.Text = SharedText.Format("Shell.OpenDefinitionFailedStatus", ex.Message); }
    }

    private static void AttachContentCloseGuard(LayoutDocument doc)
    {
        doc.Closing += (_, e) =>
        {
            if (doc.Content is IDataWindowSessionContent content && !content.CanClose())
                e.Cancel = true;
        };
    }

    // ------------------------------------------------------------------
    // Content building (PRD-003 T5)
    // ------------------------------------------------------------------

    /// <summary>
    /// Builds the content for a data window instance. Looks up the content
    /// registration, returns the module's view, or a placeholder if no
    /// registration exists. Never throws.
    /// </summary>
    private object BuildInstanceContent(
        string moduleId, DataWindowDescriptor descriptor)
    {
        var registration = _contentRegistry.Get(moduleId);

        if (registration == null)
        {
            Trace.TraceWarning(
                $"Module '{moduleId}' has a descriptor but no content " +
                "registration. Showing placeholder.");
            return BuildPlaceholder(ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName),
                SharedText.Get("Shell.MissingContentRegistrationPlaceholder"));
        }

        var firstMode = descriptor.Modes.FirstOrDefault();
        if (firstMode == null)
        {
            return BuildPlaceholder(ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName),
                SharedText.Get("Shell.ModuleHasNoModesPlaceholder"));
        }

        var modeFactory = registration.GetMode(firstMode.Name);
        if (modeFactory == null)
        {
            return BuildPlaceholder(ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName),
                SharedText.Format("Shell.MissingModeFactoryPlaceholder", ShellLabels.ModeLabel(firstMode.Name)));
        }

        try
        {
            return new ModuleModeHost(descriptor, registration);
        }
        catch (Exception ex)
        {
            StatusText.Text = SharedText.Format("Shell.CreateWorkspaceFailedStatus", ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName), ex.Message);
            return BuildPlaceholder(ShellLabels.ModuleTitle(moduleId, descriptor.DisplayName),
                SharedText.Format("Shell.ModeFactoryErrorPlaceholder", ex.Message));
        }
    }

    private object BuildPlaceholder(string moduleName, string detail)
    {
        var grid = new Grid();
        grid.SetResourceReference(
            Panel.BackgroundProperty, "Theme.BackgroundDeep");

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var title = new TextBlock
        {
            Text = moduleName,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        title.SetResourceReference(
            TextBlock.ForegroundProperty, "Theme.TextMuted");

        var msg = new TextBlock
        {
            Text = detail,
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        msg.SetResourceReference(
            TextBlock.ForegroundProperty, "Theme.TextFaint");

        stack.Children.Add(title);
        stack.Children.Add(msg);
        grid.Children.Add(stack);
        return grid;
    }

    // ------------------------------------------------------------------
    // Layout helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// True when the document is attached to the DockManager's live
    /// layout tree. Parent != null alone is not enough: layout reset
    /// builds a new tree and orphaned docs keep a parent in the old one.
    /// </summary>
    private bool IsInActiveLayout(LayoutContent doc)
        => doc.Parent != null
           && ReferenceEquals(doc.Root, DockManager.Layout);

    /// <summary>
    /// Finds the first LayoutDocumentPane in the AvalonDock layout tree.
    /// This is the pane that hosts Welcome and editor tabs.
    /// </summary>
    private LayoutDocumentPane? GetDocumentPane()
    {
        if (DockManager?.Layout?.RootPanel == null) return null;
        return FindFirst<LayoutDocumentPane>(DockManager.Layout.RootPanel);
    }

    private static T? FindFirst<T>(ILayoutElement root) where T : class
    {
        if (root is T match) return match;
        if (root is ILayoutContainer container)
        {
            foreach (var child in container.Children)
            {
                var found = FindFirst<T>(child);
                if (found != null) return found;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------
    // Status bar
    // ------------------------------------------------------------------

    private void UpdateStatus(GameDatabase gameDb)
    {
        if (gameDb.IsOpen)
        {
            StatusText.Text = UiText.Get(gameDb.CanEditSource ? "DbLoaded" : "TranslationOnlyStatus");
            StatusText.ClearValue(ForegroundProperty);
        }
        else
        {
            StatusText.Text =
                string.Format(UiText.Get("DbMissing"), gameDb.FilePath);
            if (TryFindResource("Theme.Warning") is Brush warningBrush)
                StatusText.Foreground = warningBrush;
        }
    }
}
