// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Db.App;
using MistModules.Contracts;
using MistModules.Npcs.Services;
using MistUi.Blender;

namespace MistApp.Shell;

public sealed partial class SummonsView : UserControl, IDataWindowSessionContent
{
    private const int BatchSize = 500;
    private static readonly string[] TypeIds = ["All types", "Mounts", "Battle Pets", "NPCs"];
    private static readonly string[] TypeLabelKeys = ["Npcs.SummonsAllTypesFilter", "Npcs.SummonsMountsFilter", "Npcs.SummonsBattlePetsFilter", "Npcs.SummonsNpcTypeFilter"];
    private readonly SummonCatalogue catalogue;
    private readonly AppDatabase appDb;
    private readonly IconLoader icons;
    private readonly TextBox search = new() { ToolTip = UiText.Get("Npcs.SummonsSearchHint") };
    private readonly ComboBox type = new(), family = new(), groups = new();
    private readonly DataGrid list = new() { AutoGenerateColumns = false, IsReadOnly = true,
        CanUserAddRows = false, CanUserReorderColumns = false, SelectionMode = DataGridSelectionMode.Single,
        SelectionUnit = DataGridSelectionUnit.FullRow, HeadersVisibility = DataGridHeadersVisibility.Column };
    private readonly ObservableCollection<ModelRow> rows = [];
    private readonly TextBlock count = new(), title = new() { FontWeight = FontWeights.SemiBold },
        armourStatus = new() { TextWrapping = TextWrapping.Wrap },
        annotationStatus = new() { TextWrapping = TextWrapping.Wrap },
        previewStatus = new() { Text = UiText.Get("Npcs.SummonsSelectModelThenOpenPreview"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox groupName = new() { IsEnabled = false }, notes = new() { IsEnabled = false, AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap, Height = 75, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button save = new() { Content = UiText.Get("Npcs.SummonsSaveModelAnnotations"), IsEnabled = false },
        openPreview = new() { Content = UiText.Get("Npcs.SummonsOpenBlenderPreview"), IsEnabled = false },
        bare = new() { Content = UiText.Get("Npcs.SummonsShowModelWithoutArmour"), IsEnabled = false };
    private readonly StackPanel armour = new();
    private readonly BlenderFrameView viewport = new() { Visibility = Visibility.Hidden };
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly Dictionary<long, SummonModelAnnotation> annotations = [], drafts = [];
    private readonly Dictionary<long, SummonArmour> equipped = [];
    private readonly Dictionary<SummonArmour, ToggleButton> armourButtons = [];
    private IReadOnlyList<SummonModel> models = [];
    private ModelRow[] matches = [];
    private SummonModel? selected;
    private NativeBlenderSession? native;
    private string? executable;
    private long? lastRenderedModel;
    private int selectionVersion, renderVersion;
    private bool initialized, changing, filling, rendering, syncingArmour;
    private SessionState? pendingState;
    private ResultColumn sortColumn;
    private bool sortDescending;

    public SummonsView(SummonCatalogue catalogue, AppDatabase appDb, IconLoader icons)
    {
        this.catalogue = catalogue;
        this.appDb = appDb;
        this.icons = icons;

        var root = new Grid { Margin = new Thickness(8) };
        root.ColumnDefinitions.Add(new() { Width = new GridLength(380), MinWidth = 235 });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star), MinWidth = 225 });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(280), MinWidth = 170 });
        Content = root;

        var browser = new DockPanel();
        var filters = new StackPanel();
        AddField(filters, UiText.Get("Common.Search"), search);
        AddField(filters, UiText.Get("Npcs.SummonsTypeFilterLabel"), type);
        AddField(filters, UiText.Get("Npcs.SummonsFamilyColumn"), family);
        AddField(filters, UiText.Get("Npcs.SummonsGroupColumn"), groups);
        filters.Margin = new Thickness(0, 0, 0, 6);
        DockPanel.SetDock(filters, Dock.Top);
        browser.Children.Add(filters);
        count.Margin = new Thickness(2, 5, 2, 0);
        DockPanel.SetDock(count, Dock.Bottom);
        browser.Children.Add(count);
        MakeList();
        browser.Children.Add(list);
        Place(root, browser, 0);

        var preview = new DockPanel { Margin = new Thickness(7, 0, 7, 0) };
        var previewBar = new StackPanel();
        previewBar.Children.Add(title);
        var actions = new WrapPanel { Margin = new Thickness(0, 5, 0, 5) };
        actions.Children.Add(openPreview);
        bare.Margin = new Thickness(5, 0, 0, 0);
        actions.Children.Add(bare);
        previewBar.Children.Add(actions);
        previewBar.Children.Add(previewStatus);
        DockPanel.SetDock(previewBar, Dock.Top);
        preview.Children.Add(previewBar);
        preview.Children.Add(viewport);
        Place(root, preview, 2);

        var side = new DockPanel();
        var editor = new StackPanel();
        AddField(editor, UiText.Get("Npcs.SummonsModelGroupEditorLabel"), groupName);
        AddField(editor, UiText.Get("Npcs.SummonsModelNotesEditorLabel"), notes);
        editor.Children.Add(save);
        editor.Children.Add(annotationStatus);
        DockPanel.SetDock(editor, Dock.Bottom);
        side.Children.Add(editor);
        var armourHeader = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
        armourHeader.Children.Add(new TextBlock { Text = UiText.Get("Npcs.SummonsPetArmourHeading"), FontWeight = FontWeights.SemiBold });
        armourStatus.Text = UiText.Get("Npcs.SummonsSelectModelForArmour");
        armourHeader.Children.Add(armourStatus);
        DockPanel.SetDock(armourHeader, Dock.Top);
        side.Children.Add(armourHeader);
        side.Children.Add(new ScrollViewer { Content = armour, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Place(root, side, 4);
        foreach (var column in new[] { 1, 3 })
        {
            var splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns };
            splitter.SetResourceReference(BackgroundProperty, "Theme.PanelBackground");
            Place(root, splitter, column);
        }

        type.SelectedValuePath = nameof(FilterChoice.Value);
        type.ItemsSource = TypeIds.Select((id, index) => new FilterChoice(UiText.Get(TypeLabelKeys[index]), id)).ToArray();
        search.TextChanged += (_, _) => Refresh();
        type.SelectionChanged += (_, _) => Refresh();
        family.SelectionChanged += (_, _) => Refresh();
        groups.SelectionChanged += (_, _) => Refresh();
        list.SelectionChanged += async (_, _) => { if (!changing) await SelectAsync((list.SelectedItem as ModelRow)?.Model); };
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (!filling && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 10) AppendBatch();
        }));
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(list, source) is DataGridRow { IsSelected: true })
                ClearArmour();
        };
        groupName.TextChanged += (_, _) => DraftAnnotation();
        notes.TextChanged += (_, _) => DraftAnnotation();
        saveTimer.Tick += (_, _) => FlushAnnotations();
        save.Click += (_, _) => FlushAnnotations();
        openPreview.Click += (_, _) =>
        {
            executable ??= BlenderExecutablePicker.SelectExecutable();
            if (executable != null) QueuePreview(forceFit: true);
        };
        bare.Click += (_, _) => ClearArmour();
        Loaded += async (_, _) =>
        {
            if (!initialized) await InitializeAsync();
            if (executable != null && IsLoaded && native == null) QueuePreview();
        };
        Unloaded += (_, _) => ReleasePreview();
    }

    private static void AddField(Panel panel, string label, FrameworkElement input)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 2) });
        panel.Children.Add(input);
    }

    private static void Place(Grid grid, UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static string Capitalize(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
