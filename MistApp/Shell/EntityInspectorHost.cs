// Author: AAmistAI
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows;
using MistCore.Data.Imaging;
using MistCore.DataWindow;
using MistCore.Db.Game.Editing;
using MistCore.Db.Game;
using MistCore.Localisation;
using MistModules.Contracts;
using MistUi.Information;

namespace MistApp.Shell;

/// <summary>The shell owns modeless inspectors. Modules supply loaders without depending on each other.</summary>
public sealed class EntityInspectorHost(GameDatabase database, IconLoader? icons = null, Action<string, long>? openEditor = null)
{
    private readonly GameDatabase _database = database;
    private readonly Dictionary<string, Func<EntityService>> _providers = [];
    private readonly Dictionary<string, string> _editorModules = [];
    private readonly Action<string, long>? _openEditor = openEditor;
    private readonly Dictionary<Window, Inspector> _windows = [];
    public void Register(string table, Func<EntityService> provider, string? editorModule = null)
    {
        _providers[table] = provider;
        if (editorModule is not null) _editorModules[table] = editorModule;
    }
    public void Open(Window? owner, PinnedReference reference)
    {
        if (owner is null) return;
        if (!_windows.TryGetValue(owner, out var inspector))
        {
            inspector = new Inspector(this) { Owner = owner };
            _windows.Add(owner, inspector);
            inspector.Closed += (_, _) => _windows.Remove(owner);
            inspector.Show();
        }
        inspector.Navigate(reference); inspector.Activate();
    }
    private ImageSource? Icon(string? filename) => !string.IsNullOrWhiteSpace(filename) && icons?.Load(filename) is { } image ? MistUi.MapViewport.DdsBitmap.Create(image) : null;
    private sealed class Inspector : Window
    {
        private readonly EntityInspectorHost _host;
        private readonly StackPanel _body = new();
        private readonly Button _back = new() { Content = UiText.Get("Entities.InspectorBackButton"), Margin = new Thickness(0, 0, 8, 0) };
        private readonly Button _edit = new() { Content = UiText.Get("Entities.OpenDefinitionEditorButton") };
        private readonly Stack<PinnedReference> _history = [];
        private PinnedReference? _current;
        private int _version;
        public Inspector(EntityInspectorHost host)
        {
            _host = host; Title = UiText.Get("Entities.InspectorWindowTitle"); Width = 680; Height = 700; MinWidth = 440; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "Theme.PanelBackground"); SetResourceReference(ForegroundProperty, "Theme.Text");
            var root = new DockPanel { Margin = new Thickness(12) }; var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            root.SetResourceReference(Panel.BackgroundProperty, "Theme.PanelBackground");
            bar.Children.Add(_back); bar.Children.Add(_edit); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = root;
            _back.Click += (_, _) => { if (_history.TryPop(out var previous)) Navigate(previous, false); };
            _edit.Click += (_, _) =>
            {
                if (_current is { } reference && _host._editorModules.TryGetValue(reference.Table, out var module))
                    _host._openEditor?.Invoke(module, reference.Id);
            };
        }
        public async void Navigate(PinnedReference reference, bool remember = true)
        {
            if (remember && _current is { } previous && previous != reference) _history.Push(previous);
            _current = reference; var version = ++_version;
            _back.IsEnabled = _history.Count > 0; _edit.IsEnabled = false; _body.Children.Clear(); _body.Children.Add(new TextBlock { Text = UiText.Get("Entities.InspectorLoadingStatus") });
            try
            {
                var loaded = await Task.Run(() =>
                {
                    using var reader = new GameInformationReader(_host._database);
                    var entity = reader.Resolve(reference);
                    var service = _host._providers.TryGetValue(reference.Table, out var factory) ? factory() : new EntityService(_host._database, new(reference.Table, reference.Table, [], [], []));
                    var detail = entity.Exists ? service.Load(reference.Id) : null;
                    var fields = detail is null ? new Dictionary<string, FieldPresentation>() : service.GetFieldPresentations(detail);
                    var links = new Dictionary<string, EntityInformation>();
                    foreach (var row in detail?.Records ?? [])
                        foreach (var column in row.Columns)
                            if (fields.GetValueOrDefault(row.Table + "." + column.Name)?.Definition.ReferenceTable is { } table && EntityValue.Number(row, column.Name) is var id && id > 0)
                                links[row.Key + "." + column.Name] = reader.Resolve(new(table, id));
                    return (Entity: entity, Detail: detail, Fields: fields, Links: links, Icon: _host.Icon(entity.Icon));
                });
                if (version != _version || !IsVisible) return;
                _body.Children.Clear(); Title = UiText.Format("Entities.DefinitionNameWithId", loaded.Entity.Name, reference.Id);
                _body.Children.Add(new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
                if (loaded.Icon is { } image) _body.Children.Add(new Image { Source = image, Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Left });
                if (loaded.Detail is null) { _body.Children.Add(new TextBlock { Text = UiText.Get("Entities.DefinitionUnavailableNotice") }); return; }
                _edit.IsEnabled = _host._openEditor is not null && _host._editorModules.ContainsKey(reference.Table);
                var root = loaded.Detail.Records.Single(r => r.Table == reference.Table && r.Id == reference.Id);
                TextBlock Field(EntityRecord row, string name)
                {
                    var value = EntityValue.Format(row.Values.GetValueOrDefault(name));
                    var metadata = loaded.Fields.GetValueOrDefault(row.Table + "." + name);
                    if (metadata?.Definition.EnumTable is not null && long.TryParse(value, out var id))
                        value = UiText.Format("Entities.DefinitionNameWithId", metadata.Options.FirstOrDefault(o => o.Id == id)?.Name ?? UiText.Get("Entities.UnknownEnumValueLabel"), id);
                    var field = new TextBlock { Text = UiText.Format("Entities.InspectorFieldWithValue", GameInformationReader.FieldCaption(name), value), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) };
                    if (loaded.Links.GetValueOrDefault(row.Key + "." + name) is { } entity)
                    {
                        field.Text = ""; field.Inlines.Add(new Run(UiText.Format("Entities.InspectorFieldWithLinkPrefix", GameInformationReader.FieldCaption(name))));
                        field.Inlines.Add(EntityLink.Create(entity, next => Navigate(next), _host.Icon));
                    }
                    FieldHelp.Apply(field, metadata?.Definition.Description ?? $"{row.Table}.{name}");
                    return field;
                }
                foreach (var key in new[] { "level", "npc_kind_id", "npc_grade_id", "char_race_id", "model_kind_id", "faction_id", "description", "desc", "model", "model_id", "group_id" })
                    if (root.Values.TryGetValue(key, out var value) && EntityValue.Format(value).Length > 0) _body.Children.Add(Field(root, key));
                foreach (var row in loaded.Detail.Records.Where(r => r.Table != "localized_texts"))
                {
                    var panel = new StackPanel();
                    foreach (var column in row.Columns) panel.Children.Add(Field(row, column.Name));
                    _body.Children.Add(new Expander { Header = UiText.Format("Entities.InspectorTableTitleWithId", GameInformationReader.Humanize(row.Table), row.Id), Content = panel, Margin = new Thickness(0, 8, 0, 0) });
                }
            }
            catch (Exception ex) { if (version == _version && IsVisible) { _body.Children.Clear(); _body.Children.Add(new TextBlock { Text = UiText.Format("Entities.ExceptionWithTechnicalDetails", UiText.Get("Entities.InspectorLoadFailedStatus"), ex.Message), TextWrapping = TextWrapping.Wrap }); } }
        }
    }
}
