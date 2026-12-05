// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

/// <summary>Independent craft-pack membership editor. Browse selections never filter the main lists.</summary>
public sealed class WorkbenchEditorWindow : Window
{
    private readonly CraftService _service;
    private readonly Func<string?,BitmapSource?> _icons;
    private readonly long? _craftId;
    private readonly Action _saved;
    private WorkbenchCatalog _catalog;
    private HashSet<long> _original, _assigned;
    private readonly HashSet<long> _professions=[];
    private bool _allProfessions, _selecting, _settingProfessions;
    private CraftPickerRow? _selectedPack;
    private SearchPane? _packSelectionSource, _benchSelectionSource;
    private readonly TextBlock _status=new() { Margin=new Thickness(4),TextWrapping=TextWrapping.Wrap };
    private readonly TextBlock _materialsTitle=new() { Text=UiText.Get("Crafts.SelectRecipeToSeeMaterials"),Margin=new Thickness(4) };
    private readonly WrapPanel _materials=new() { Margin=new Thickness(4) };
    private readonly ObservableCollection<CraftPickerRow> _assignedRows=[];
    private readonly ListView _assignedList=new() { HorizontalContentAlignment=HorizontalAlignment.Stretch };
    private readonly List<ToggleButton> _professionButtons=[];
    private readonly SearchPane _benches, _packs, _packBenches, _benchPacks, _crafts;
    private readonly Button _add, _apply, _revert;
    private readonly IconConverter _iconConverter;
    private bool Dirty => !_original.SetEquals(_assigned);
    public sealed record ProfessionBench(long Id,string Name,string Profession,long CraftCount,long PackCount)
    {
        public string Display=>$"{Name} (#{Id})";
    }
    // List-level relationship state keeps recycled rows current without replacing results or selection.
    public static readonly DependencyProperty RelatedIdsProperty=DependencyProperty.RegisterAttached(
        "RelatedIds",typeof(IReadOnlySet<long>),typeof(WorkbenchEditorWindow),new PropertyMetadata(null));
    public static IReadOnlySet<long>? GetRelatedIds(DependencyObject target)=>(IReadOnlySet<long>?)target.GetValue(RelatedIdsProperty);
    public static void SetRelatedIds(DependencyObject target,IReadOnlySet<long> value)=>target.SetValue(RelatedIdsProperty,value);
    private sealed class RelatedForegroundConverter : IMultiValueConverter
    {
        public object Convert(object[] values,Type targetType,object parameter,CultureInfo culture)
        {
            if(values.Length<3 || values[2] is not ListView list)return Binding.DoNothing;
            var related=values[0] is long id && values[1] is IReadOnlySet<long> ids && ids.Contains(id);
            return list.TryFindResource(related?"Theme.Success":"Theme.Text") ?? Binding.DoNothing;
        }
        public object[] ConvertBack(object value,Type[] targetTypes,object parameter,CultureInfo culture)=>throw new NotSupportedException();
    }
    private sealed class IconConverter(Func<string?,BitmapSource?> icons) : IValueConverter
    {
        public object? Convert(object value,Type targetType,object parameter,CultureInfo culture)=>icons(value as string);
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>throw new NotSupportedException();
    }
    private sealed class SearchPane
    {
        public readonly DockPanel Root=new() { Margin=new Thickness(4) };
        public readonly ListView List=new() { HorizontalContentAlignment=HorizontalAlignment.Stretch };
        public readonly TextBox Query=new() { MinHeight=28,VerticalContentAlignment=VerticalAlignment.Center };
        public readonly TextBlock Count=new() { Visibility=Visibility.Collapsed,Margin=new Thickness(2,5,2,0) };
        public void ShowCount(int shown,int? total=null)
        {
            Count.Visibility=Visibility.Visible;Count.Text=total is { } value?UiText.Format("Crafts.RecipeCategoryResultCount", shown, value):$"{shown:N0}";
        }
        public SearchPane(Window owner,string title,Action changed)
        {
            var top=new StackPanel();top.Children.Add(new TextBlock { Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,5) });
            var search=new DockPanel { Margin=new Thickness(0,0,0,6) };
            var clear=new Button { Content="X",Width=25,Padding=new Thickness(0),ToolTip=UiText.Get("Crafts.ClearWorkbenchSearch"),Margin=new Thickness(3,0,0,0) };
            clear.Click+=(_,_)=>Query.Clear();DockPanel.SetDock(clear,Dock.Right);search.Children.Add(clear);search.Children.Add(Query);top.Children.Add(search);
            DockPanel.SetDock(top,Dock.Top);Root.Children.Add(top);DockPanel.SetDock(Count,Dock.Bottom);Root.Children.Add(Count);Root.Children.Add(List);
            VirtualizingPanel.SetIsVirtualizing(List,true);VirtualizingPanel.SetIsVirtualizingWhenGrouping(List,true);
            VirtualizingPanel.SetVirtualizationMode(List,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(List,true);
            ScrollViewer.SetHorizontalScrollBarVisibility(List,ScrollBarVisibility.Disabled);
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
            timer.Tick+=(_,_)=>{timer.Stop();changed();};Query.TextChanged+=(_,_)=>{timer.Stop();timer.Start();};owner.Closed+=(_,_)=>timer.Stop();
        }
        public bool Matches(CraftPickerRow row)=>row.Name.Contains(Query.Text.Trim(),StringComparison.OrdinalIgnoreCase)||row.Id.ToString()==Query.Text.Trim();
    }
    public WorkbenchEditorWindow(CraftService service,Func<string?,BitmapSource?> icons,long? craftId,long skillId,
        long itemId,string itemName,string? itemIcon,IEnumerable<long> pending,Action saved)
    {
        _service=service;_icons=icons;_craftId=craftId;_saved=saved;_iconConverter=new(icons);
        Title=UiText.Get("Crafts.EditRecipeWorkbenches");Width=1280;Height=820;MinWidth=1000;MinHeight=640;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        _catalog=service.GetWorkbenchCatalog();_original=craftId is { } id?service.GetCraftPackIds(id):[];_assigned=new(_original);_assigned.UnionWith(pending);
        var profession=service.GetSkillProfession(skillId);_professions.Add(profession);
        var root=new DockPanel { Margin=new Thickness(12) };Content=root;
        var top=new DockPanel { Margin=new Thickness(4,0,4,8) };DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        var identity=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,16,0) };
        identity.Children.Add(new Image { Source=icons(itemIcon),Width=32,Height=32,Margin=new Thickness(0,0,8,0) });
        identity.Children.Add(new TextBlock { Text=UiText.Format("Crafts.WorkbenchRecipeItemSubtitle", itemName, itemId)+(craftId is { } craft?UiText.Format("Crafts.RecipeNumberLabel", craft):UiText.Get("Crafts.NewRecipeMustBeAppliedBeforeLinkingWorkbench")),VerticalAlignment=VerticalAlignment.Center });
        DockPanel.SetDock(identity,Dock.Left);top.Children.Add(identity);
        var filterBar=new WrapPanel { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right };top.Children.Add(filterBar);
        filterBar.Children.Add(MakeButton(UiText.Get("Crafts.SelectAllProfessions"),()=>SetProfessions(true)));filterBar.Children.Add(MakeButton(UiText.Get("Crafts.DeselectAllProfessions"),()=>SetProfessions(false)));
        foreach(var p in _catalog.Professions)
        {
            var icon=icons(p.IconFilename);
            var toggle=new ToggleButton { Tag=p.Id,IsChecked=p.Id==profession,ToolTip=p.Name,MinWidth=28,Height=28,Margin=new Thickness(2),Padding=new Thickness(0) };
            toggle.SetResourceReference(StyleProperty,"Theme.CompactFilterToggle");
            toggle.Content=icon is null?new TextBlock { Text=p.Name,FontSize=10 }:new Image { Source=icon,Width=26,Height=26 };
            toggle.Checked+=(_,_)=>ProfessionChanged();toggle.Unchecked+=(_,_)=>ProfessionChanged();_professionButtons.Add(toggle);filterBar.Children.Add(toggle);
        }
        var footer=new DockPanel { Margin=new Thickness(4,6,4,0) };DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var buttons=new StackPanel { Orientation=Orientation.Horizontal };DockPanel.SetDock(buttons,Dock.Right);footer.Children.Add(buttons);
        _apply=MakeButton(UiText.Get("Common.Apply"),Apply);_revert=MakeButton(UiText.Get("Crafts.RevertRecipeEdits"),Revert);buttons.Children.Add(_apply);buttons.Children.Add(_revert);buttons.Children.Add(MakeButton(UiText.Get("Common.Close"),Close));footer.Children.Add(_status);
        _benches=new(this,UiText.Get("Crafts.RecipeWorkbenchesHeading"),()=>Run(RefreshBrowsers));_packs=new(this,UiText.Get("Crafts.WorkbenchRecipePacksHeading"),()=>Run(RefreshPacks));
        _packBenches=new(this,UiText.Get("Crafts.WorkbenchesThatUseSelectedPackHeading"),()=>Run(RefreshPackBenches));
        _benchPacks=new(this,UiText.Get("Crafts.PacksUsedBySelectedWorkbenchHeading"),()=>Run(RefreshBenchPacks));
        _crafts=new(this,UiText.Get("Crafts.RecipesInSelectedPackHeading"),()=>Run(RefreshCrafts));
        var grid=new Grid();root.Children.Add(grid);
        for(int i=0;i<3;i++)grid.ColumnDefinitions.Add(new() { Width=new GridLength(1,GridUnitType.Star),MinWidth=260 });
        grid.Children.Add(SplitColumn(_benches.Root,_packBenches.Root));
        var middle=SplitColumn(_packs.Root,_benchPacks.Root);Grid.SetColumn(middle,1);grid.Children.Add(middle);
        var right=new Grid();right.RowDefinitions.Add(new() { Height=new GridLength(2,GridUnitType.Star),MinHeight=120 });
        right.RowDefinitions.Add(new() { Height=GridLength.Auto });right.RowDefinitions.Add(new() { Height=new GridLength(1.5,GridUnitType.Star),MinHeight=130 });
        right.Children.Add(_crafts.Root);
        var materialPanel=new DockPanel();DockPanel.SetDock(_materialsTitle,Dock.Top);materialPanel.Children.Add(_materialsTitle);
        materialPanel.Children.Add(new ScrollViewer { Content=_materials,MaxHeight=104,MinHeight=60,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        Grid.SetRow(materialPanel,1);right.Children.Add(materialPanel);
        var assignedPanel=new DockPanel { Margin=new Thickness(4,6,4,0) };
        var assignedTitle=new TextBlock { Text=UiText.Get("Crafts.WorkbenchAssignedRecipePacksHeading"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,6) };DockPanel.SetDock(assignedTitle,Dock.Top);assignedPanel.Children.Add(assignedTitle);
        _add=MakeButton(UiText.Get("Crafts.AddSelectedRecipeToWorkbenchPack"),AddSelected);
        AutomationProperties.SetAutomationId(_add, "WorkbenchAddRecipeToPack");DockPanel.SetDock(_add,Dock.Bottom);assignedPanel.Children.Add(_add);
        var assignedList=_assignedList;assignedList.ItemsSource=_assignedRows;assignedPanel.Children.Add(assignedList);
        assignedList.SetResourceReference(ItemsControl.ItemContainerStyleProperty,"Theme.ColumnListItem");
        var assignedView=new GridView { AllowsColumnReorder=false };assignedList.View=assignedView;
        assignedView.Columns.Add(new() { Header=UiText.Get("Common.Id"),Width=52,CellTemplate=ColumnText("Id",true) });
        var assignedName=new GridViewColumn { Header=UiText.Get("Common.Name"),Width=180,CellTemplate=ColumnText("Name") };assignedView.Columns.Add(assignedName);
        assignedView.Columns.Add(new() { Header="",Width=28,CellTemplate=AssignedTemplate() });
        assignedList.SizeChanged+=(_,_)=>assignedName.Width=Math.Max(70,assignedList.ActualWidth-108);
        assignedList.SelectionChanged+=(_,_)=>
        {
            if(_selecting||assignedList.SelectedItem is not CraftPickerRow row)return;
            Run(()=> { _selecting=true;try{_packs.List.SelectedItem=null;_benchPacks.List.SelectedItem=null;}finally{_selecting=false;}
                _selectedPack=row;_packSelectionSource=null;RefreshPackBenches();RefreshCrafts();UpdateState(); });
        };
        Grid.SetRow(assignedPanel,2);right.Children.Add(assignedPanel);Grid.SetColumn(right,2);grid.Children.Add(right);
        _benches.List.Name="WorkbenchBrowse";_packs.List.Name="PackBrowse";_packBenches.List.Name="PackWorkbenches";_benchPacks.List.Name="WorkbenchPacks";_crafts.List.Name="PackCrafts";assignedList.Name="AssignedPacks";
        _benches.Count.Name="WorkbenchResultCount";_packs.Count.Name="PackResultCount";_crafts.Count.Name="CraftResultCount";
        _crafts.ShowCount(0);
        ConfigureColumns(_benches.List,false,false);ConfigureColumns(_packBenches.List,false,false);
        ConfigureColumns(_packs.List,true,false);ConfigureColumns(_benchPacks.List,true,false);ConfigureColumns(_crafts.List,false,true);
        var header=new FrameworkElementFactory(typeof(TextBlock));header.SetBinding(TextBlock.TextProperty,new Binding("Name"));header.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);header.SetValue(FrameworkElement.MarginProperty,new Thickness(4,10,4,5));
        header.SetResourceReference(TextBlock.ForegroundProperty,"Theme.TextBright");_benches.List.GroupStyle.Add(new GroupStyle { HeaderTemplate=new DataTemplate { VisualTree=header },ContainerStyle=TryFindResource("Theme.ColumnListGroup") as Style });
        _packs.List.SelectionChanged+=(_,_)=>SelectPack(_packs,_benchPacks);
        _benchPacks.List.SelectionChanged+=(_,_)=>SelectPack(_benchPacks,_packs);
        _benches.List.SelectionChanged+=(_,_)=>SelectBench(_benches,_packBenches);
        _packBenches.List.SelectionChanged+=(_,_)=>SelectBench(_packBenches,_benches);
        _crafts.List.SelectionChanged+=(_,_)=>Run(RefreshMaterials);
        RefreshBrowsers();RefreshAssigned();
        Closing+=(_,e)=> { if(Dirty && MessageBox.Show(this,UiText.Get("Crafts.DiscardRecipePackMembershipEditsPrompt"),UiText.Get("Crafts.EditRecipeWorkbenches"),MessageBoxButton.OKCancel)!=MessageBoxResult.OK)e.Cancel=true; };
    }
    private Button MakeButton(string text,Action action)
    {
        var button=new Button { Content=text,Padding=new Thickness(9,5,9,5),Margin=new Thickness(3),MinHeight=28 };
        button.Click+=(_,_)=>Run(action);return button;
    }
    private void Run(Action action) { try { action(); }catch(Exception ex){_status.Text=ex.Message;} }
    private static Grid SplitColumn(UIElement top,UIElement bottom)
    {
        var grid=new Grid();grid.RowDefinitions.Add(new() { Height=new GridLength(2,GridUnitType.Star),MinHeight=100 });
        grid.RowDefinitions.Add(new() { Height=new GridLength(7) });grid.RowDefinitions.Add(new() { Height=new GridLength(1,GridUnitType.Star),MinHeight=90 });
        grid.Children.Add(top);var splitter=new GridSplitter { Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext };
        splitter.SetResourceReference(BackgroundProperty,"Theme.BorderSubtle");Grid.SetRow(splitter,1);grid.Children.Add(splitter);Grid.SetRow(bottom,2);grid.Children.Add(bottom);return grid;
    }
    private void SetProfessions(bool all)
    {
        _settingProfessions=true;foreach(var b in _professionButtons)b.IsChecked=all;_settingProfessions=false;_allProfessions=all;
        _professions.Clear();if(all)_professions.UnionWith(_catalog.Professions.Select(p=>p.Id));RefreshBrowsers();
    }
    private void ProfessionChanged()
    {
        if(_settingProfessions)return;_allProfessions=false;_professions.Clear();_professions.UnionWith(_professionButtons.Where(b=>b.IsChecked==true).Select(b=>(long)b.Tag));Run(RefreshBrowsers);
    }
    private void RefreshBrowsers()
    {
        var matching=_catalog.MatchingPacks(_professions,_allProfessions);
        var professionNames=_catalog.Professions.ToDictionary(p=>p.Id,p=>p.Name);
        var byPack=_catalog.PackProfessions.GroupBy(p=>p.PackId).ToDictionary(g=>g.Key,g=>g.Select(p=>p.ProfessionId).ToHashSet());
        var links=_catalog.Links.GroupBy(l=>l.BenchId).ToDictionary(g=>g.Key,g=>g.Select(l=>l.PackId).ToHashSet());
        var rows=new List<ProfessionBench>();
        foreach(var bench in _catalog.Benches.Where(_benches.Matches))
        {
            var packs=links.GetValueOrDefault(bench.Id,[]);if(!packs.Overlaps(matching))continue;
            var professions=packs.Where(byPack.ContainsKey).SelectMany(p=>byPack[p]).Distinct().Where(p=>_allProfessions||_professions.Contains(p)).ToList();
            if(professions.Count==0 && _allProfessions)rows.Add(new(bench.Id,bench.Name,UiText.Get("Crafts.WorkbenchProfessionHasNoRecipes"),bench.CraftCount,bench.PackCount));
            foreach(var p in professions)rows.Add(new(bench.Id,bench.Name,professionNames.GetValueOrDefault(p,UiText.Format("Crafts.RecipeProfessionNumberLabel", p)),bench.CraftCount,bench.PackCount));
        }
        var view=new ListCollectionView(rows.OrderBy(r=>r.Profession).ThenBy(r=>r.Id).ToList());view.GroupDescriptions.Add(new PropertyGroupDescription(UiText.Get("Crafts.RecipeProfessionFilterLabel")));
        var previous=_benches.List.SelectedItem as ProfessionBench;
        _selecting=true;
        try { _benches.List.ItemsSource=view;_benches.List.SelectedItem=previous is null?null:rows.FirstOrDefault(r=>r.Id==previous.Id&&r.Profession==previous.Profession); }
        finally { _selecting=false; }
        if(_benchSelectionSource==_benches && previous is not null && _benches.List.SelectedItem is null)
        { _selectedBench=null;_benchSelectionSource=null;RefreshBenchPacks(); }
        _benches.ShowCount(rows.Select(r=>r.Id).Distinct().Count(),_catalog.Benches.Count);
        RefreshPacks();
    }
    private void RefreshPacks()
    {
        var allowed=_catalog.MatchingPacks(_professions,_allProfessions);SetRows(_packs,_catalog.Packs.Where(p=>allowed.Contains(p.Id)&&_packs.Matches(p)));
        _packs.ShowCount(_packs.List.Items.Count,_catalog.Packs.Count);
    }
    private void SetRows(SearchPane pane,IEnumerable<CraftPickerRow> rows)
    {
        var selected=pane.List.SelectedItem as CraftPickerRow;var list=rows.ToList();
        _selecting=true;
        try { pane.List.ItemsSource=list;pane.List.SelectedItem=selected is null?null:list.FirstOrDefault(r=>r.Id==selected.Id); }
        finally { _selecting=false; }
        if(pane==_benchSelectionSource && selected is not null && pane.List.SelectedItem is null)
        { _selectedBench=null;_benchSelectionSource=null;RefreshBenchPacks(); }
        if(pane==_packSelectionSource && selected is not null && pane.List.SelectedItem is null)
        { _selectedPack=null;_packSelectionSource=null;RefreshPackBenches();RefreshCrafts();UpdateState(); }
    }
    private void SelectPack(SearchPane source,SearchPane other)
    {
        if(_selecting||source.List.SelectedItem is not CraftPickerRow row)return;
        Run(()=> { _selecting=true;try{other.List.SelectedItem=null;_assignedList.SelectedItem=null;}finally{_selecting=false;}_selectedPack=row;_packSelectionSource=source;RefreshPackBenches();RefreshCrafts();UpdateState(); });
    }
    private long? _selectedBench;
    private void SelectBench(SearchPane source,SearchPane other)
    {
        if(_selecting)return;
        var id=source.List.SelectedItem switch { ProfessionBench b=>b.Id,CraftPickerRow b=>b.Id,_=>(long?)null };if(id is null)return;
        Run(()=>{_selecting=true;try{other.List.SelectedItem=null;}finally{_selecting=false;}_selectedBench=id;_benchSelectionSource=source;RefreshBenchPacks();});
    }
    private void RefreshPackBenches()
    {
        var ids=_catalog.Links.Where(l=>l.PackId==_selectedPack?.Id).Select(l=>l.BenchId).ToHashSet();
        SetRelatedIds(_benches.List,ids);
        SetRows(_packBenches,_catalog.Benches.Where(b=>ids.Contains(b.Id)&&_packBenches.Matches(b)));
    }
    private void RefreshBenchPacks()
    {
        var ids=_catalog.Links.Where(l=>l.BenchId==_selectedBench).Select(l=>l.PackId).ToHashSet();
        SetRelatedIds(_packs.List,ids);
        SetRows(_benchPacks,_catalog.Packs.Where(p=>ids.Contains(p.Id)&&_benchPacks.Matches(p)));
    }
    private long? _previewPack;
    private List<WorkbenchCraftPreview> _previewCrafts=[];
    private void RefreshCrafts()
    {
        if(_previewPack!=_selectedPack?.Id){_previewPack=_selectedPack?.Id;_previewCrafts=_previewPack is { } id?_service.GetWorkbenchPackCrafts(id,_catalog.CraftUsage):[];}
        var query=_crafts.Query.Text.Trim();_crafts.List.ItemsSource=_previewCrafts.Where(r=>query.Length==0||r.Id.ToString()==query||r.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||r.Products.Any(p=>p.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||p.ItemId.ToString()==query)).ToList();
        _crafts.ShowCount(_crafts.List.Items.Count);
        RefreshMaterials();
    }
    private void RefreshMaterials()
    {
        _materials.Children.Clear();var craft=_crafts.List.SelectedItem as WorkbenchCraftPreview;_materialsTitle.Text=craft is null?UiText.Get("Crafts.SelectRecipeToSeeMaterials"):UiText.Format("Crafts.CraftMaterialsForRecipeNumber", craft.Id);
        if(craft is null)return;
        foreach(var item in _service.GetWorkbenchCraftMaterials(craft.Id))
        {
            var grid=new Grid { Width=44,Height=44,Margin=new Thickness(3),ToolTip=$"{item.Amount} x {item.Name} (#{item.ItemId})" };
            grid.Children.Add(new Image { Source=_icons(item.IconFilename),Width=40,Height=40 });
            var amount=new TextBlock { Text=item.Amount.ToString("N0"),FontWeight=FontWeights.Bold,FontSize=12,Padding=new Thickness(2,0,2,0),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top };
            amount.SetResourceReference(TextBlock.BackgroundProperty,"Theme.BackgroundDeep");amount.SetResourceReference(TextBlock.ForegroundProperty,"Theme.TextBright");grid.Children.Add(amount);_materials.Children.Add(grid);
        }
        if(_materials.Children.Count==0)_materials.Children.Add(new TextBlock { Text=UiText.Get("Crafts.RecipeHasNoMaterials"),Margin=new Thickness(4) });
    }
    private void ConfigureColumns(ListView list,bool pack,bool craft)
    {
        var view=new GridView { AllowsColumnReorder=false };list.View=view;
        if(list==_benches.List || list==_packs.List)
        {
            var foreground=new MultiBinding { Converter=new RelatedForegroundConverter() };
            foreground.Bindings.Add(new Binding("Id"));
            foreground.Bindings.Add(new Binding { Path=new PropertyPath("(0)",RelatedIdsProperty),RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ListView),1) });
            foreground.Bindings.Add(new Binding { RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ListView),1) });
            var style=new Style(typeof(ListViewItem),TryFindResource("Theme.ColumnListItem") as Style);
            style.Setters.Add(new Setter(Control.ForegroundProperty,foreground));list.ItemContainerStyle=style;
        }
        else list.SetResourceReference(ItemsControl.ItemContainerStyleProperty,"Theme.ColumnListItem");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Auto);
        view.Columns.Add(new GridViewColumn { Header=UiText.Get("Common.Id"),Width=52,CellTemplate=ColumnText("Id",true) });
        if(craft)view.Columns.Add(new GridViewColumn { Header=UiText.Get("Crafts.RecipeIconColumnHeading"),Width=36,CellTemplate=CraftIconTemplate() });
        var name=new GridViewColumn { Header=UiText.Get("Common.Name"),Width=120,CellTemplate=ColumnText(craft?"ProductName":"Name",false,craft?"Description":"Name") };view.Columns.Add(name);
        if(!craft)view.Columns.Add(new GridViewColumn { Header=UiText.Get("Crafts.RecipeListHeading"),Width=48,CellTemplate=ColumnText("CraftCount",true) });
        if(!pack)view.Columns.Add(new GridViewColumn { Header=UiText.Get("Crafts.WorkbenchPackCountColumnHeading"),Width=46,CellTemplate=ColumnText("PackCount",true) });
        if(pack||craft)view.Columns.Add(new GridViewColumn { Header=UiText.Get("Crafts.PackWorkbenchCountColumnHeading"),Width=60,CellTemplate=ColumnText("BenchCount",true) });
        list.SizeChanged+=(_,_)=>name.Width=Math.Max(70,list.ActualWidth-view.Columns.Where(c=>c!=name).Sum(c=>c.Width)-28);
    }
    private static DataTemplate ColumnText(string path,bool numeric=false,string? tooltip=null)
    {
        var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new Binding(path));
        text.SetBinding(FrameworkElement.ToolTipProperty,new Binding(tooltip??path));text.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
        text.SetValue(FrameworkElement.MarginProperty,new Thickness(3,1,3,1));text.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        if(numeric)text.SetValue(TextBlock.TextAlignmentProperty,TextAlignment.Right);
        return new() { VisualTree=text };
    }
    private DataTemplate CraftIconTemplate()
    {
        // Keep the icon at native display size, but crop its top and bottom for compact rows.
        var crop=new FrameworkElementFactory(typeof(Border));crop.SetValue(FrameworkElement.WidthProperty,32d);crop.SetValue(FrameworkElement.HeightProperty,24d);
        crop.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Description"));crop.SetValue(UIElement.ClipToBoundsProperty,true);crop.SetValue(FrameworkElement.MarginProperty,new Thickness(0,1,0,1));
        var image=new FrameworkElementFactory(typeof(Image));image.SetValue(Image.WidthProperty,32d);image.SetValue(Image.HeightProperty,32d);
        image.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);image.SetBinding(Image.SourceProperty,new Binding("IconFilename") { Converter=_iconConverter });crop.AppendChild(image);
        return new() { VisualTree=crop };
    }
    private DataTemplate AssignedTemplate()
    {
        var remove=new FrameworkElementFactory(typeof(Button));remove.SetValue(ContentControl.ContentProperty,"x");remove.SetValue(FrameworkElement.ToolTipProperty,UiText.Get("Crafts.RemoveRecipeFromPackHint"));
        remove.SetValue(FrameworkElement.HeightProperty,18d);remove.SetValue(FrameworkElement.MinHeightProperty,18d);remove.SetValue(FrameworkElement.WidthProperty,20d);
        remove.SetValue(Control.PaddingProperty,new Thickness(0));remove.SetValue(FrameworkElement.MarginProperty,new Thickness(0));
        remove.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((sender,e)=>Run(()=>
        {if((sender as FrameworkElement)?.DataContext is CraftPickerRow row){_assigned.Remove(row.Id);RefreshAssigned();}e.Handled=true;})));
        return new() { VisualTree=remove };
    }
    private void AddSelected() { if(_selectedPack is not null && _craftId is not null){_assigned.Add(_selectedPack.Id);RefreshAssigned();} }
    private void RefreshAssigned()
    {
        var selected=_assignedList.SelectedItem as CraftPickerRow;_selecting=true;
        try { _assignedRows.Clear();foreach(var id in _assigned.Order())_assignedRows.Add(_catalog.Packs.FirstOrDefault(p=>p.Id==id)??new(id,UiText.Get("Crafts.RecipePackMissing")));
            _assignedList.SelectedItem=selected is null?null:_assignedRows.FirstOrDefault(p=>p.Id==selected.Id); }
        finally{_selecting=false;}
        if(selected is not null && _assignedList.SelectedItem is null && _packSelectionSource is null)
        { _selectedPack=null;RefreshPackBenches();RefreshCrafts(); }
        UpdateState();
    }
    private void UpdateState()
    {
        _add.IsEnabled=_craftId is not null && _selectedPack is not null&&!_assigned.Contains(_selectedPack.Id);
        _apply.IsEnabled=_craftId is not null&&Dirty;_revert.IsEnabled=Dirty;
        _status.Text=_craftId is null?UiText.Get("Crafts.SaveNewRecipeBeforeEditingPackMembership"):
            (_selectedPack is null?UiText.Get("Crafts.ChooseWorkbenchRecipePack"):_selectedPack.Display)+UiText.Format("Crafts.WorkbenchPackAssignmentsCount", _assigned.Count)+(Dirty?UiText.Get("Crafts.UnsavedWorkbenchMembershipStatusSuffix"):UiText.Get("Crafts.SavedWorkbenchMembershipStatusSuffix"));
    }
    private void Apply()
    {
        if(_craftId is not { } id)return;_service.ApplyWorkbenchMembership(id,_original,_assigned);_original=new(_assigned);_saved();_catalog=_service.GetWorkbenchCatalog();_previewPack=null;RefreshBrowsers();RefreshBenchPacks();RefreshPackBenches();RefreshCrafts();RefreshAssigned();
    }
    private void Revert()
    {
        _original=_craftId is { } id?_service.GetCraftPackIds(id):[];_assigned=new(_original);_saved();_catalog=_service.GetWorkbenchCatalog();_previewPack=null;RefreshBrowsers();RefreshBenchPacks();RefreshPackBenches();RefreshCrafts();RefreshAssigned();
    }
}
