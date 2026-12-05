// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MistModules.Npcs.Services;
namespace MistApp.Shell;

public sealed class NpcSpawnersView : UserControl
{
    private readonly ObservableCollection<NpcSpawnLocation> rows = [];
    private List<NpcSpawnLocation> all = [];
    private List<NpcSpawnLocation> matches = [];
    private readonly TextBox query = new() { Width = 260, Margin = new Thickness(6) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
    public NpcSpawnersView(NpcSpawnersService service)
    {
        var root = new DockPanel(); var bar = new StackPanel { Orientation = Orientation.Horizontal }; bar.Children.Add(new TextBlock {Text=UiText.Get("Npcs.SpawnersSearchByNpcZoneOrSource"),VerticalAlignment=VerticalAlignment.Center}); bar.Children.Add(query);
        var refresh = new Button {Content=UiText.Get("Npcs.SpawnersReloadPlacementFiles"),Margin=new Thickness(6)}; bar.Children.Add(refresh); DockPanel.SetDock(bar,Dock.Top); root.Children.Add(bar); DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);
        var grid = new DataGrid { IsReadOnly = true, AutoGenerateColumns = true };
        grid.AutoGeneratingColumn += (_, e) =>
        {
            e.Column.Header = e.PropertyName switch
            {
                nameof(NpcSpawnLocation.NpcId) => UiText.Get("Npcs.SpawnersNpcIdentifierColumn"),
                nameof(NpcSpawnLocation.SpawnerType) => UiText.Get("Npcs.SpawnersSpawnerTypeColumn"),
                nameof(NpcSpawnLocation.PlacementId) => UiText.Get("Npcs.SpawnersPlacementIdentifierColumn"),
                nameof(NpcSpawnLocation.Zone) => UiText.Get("Npcs.OutfitZoneFilterLabel"),
                nameof(NpcSpawnLocation.Position) => UiText.Get("Npcs.SpawnersPositionColumn"),
                nameof(NpcSpawnLocation.Source) => UiText.Get("Npcs.SpawnersSourceFileColumn"),
                nameof(NpcSpawnLocation.InstanceKey) => UiText.Get("Npcs.SpawnersInstanceKeyColumn"),
                _ => e.PropertyName
            };
            if (e.PropertyName == nameof(NpcSpawnLocation.Zone) && e.Column is DataGridTextColumn zone)
                zone.Binding = new Binding(nameof(NpcSpawnLocation.ZoneLabel));
            // ZoneLabel is the UI projection of Zone, not a second source column.
            if (e.PropertyName == nameof(NpcSpawnLocation.ZoneLabel)) e.Cancel = true;
        };
        grid.ItemsSource = rows;
        root.Children.Add(grid); Content=root;
        query.TextChanged+=(_,_)=>Filter(); grid.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{if(e.VerticalOffset+e.ViewportHeight>=e.ExtentHeight-100)More();}));
        async Task Load(){refresh.IsEnabled=false;try{all=await Task.Run(service.Read);Filter();status.Text=UiText.Format("Npcs.SpawnersLoadedPlacementCount", all.Count)+" " + string.Join("; ",service.Warnings);}catch(Exception ex){status.Text=ex.Message;}finally{refresh.IsEnabled=true;}}
        refresh.Click+=async(_,_)=>await Load(); Loaded+=async(_,_)=>{if(all.Count==0)await Load();};
    }
    private void Filter(){var q=query.Text.Trim();matches=all.Where(r=>q.Length==0||r.NpcId.ToString()==q||r.Zone.Contains(q,StringComparison.OrdinalIgnoreCase)||r.ZoneLabel.Contains(q,StringComparison.OrdinalIgnoreCase)||r.Source.Contains(q,StringComparison.OrdinalIgnoreCase)).ToList();rows.Clear();More();}
    private void More(){foreach(var row in matches.Skip(rows.Count).Take(500))rows.Add(row);}
}
