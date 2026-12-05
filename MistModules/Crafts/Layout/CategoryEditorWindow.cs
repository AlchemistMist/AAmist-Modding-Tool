// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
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

public sealed class CategoryEditorRow(RecipeCategoryNode node,long count,string parentLabel,string pathLabel,string sortKey) : INotifyPropertyChanged
{
    public RecipeCategoryNode Node { get; }=node;
    public long Id=>Node.Id;
    public string Name=>Node.IsNew ? UiText.Format("Crafts.NewRecipeCategoryDraftName", Node.Name) : Node.Name;
    public long CraftCount { get; }=count;
    public string ParentLabel { get; }=parentLabel;
    public string PathLabel { get; }=pathLabel;
    public string SortKey { get; }=sortKey;
    private bool _related;
    public bool Related { get=>_related;set{_related=value;PropertyChanged?.Invoke(this,new(nameof(Related)));} }
    public event PropertyChangedEventHandler? PropertyChanged;
}
public sealed partial class CategoryEditorWindow : Window
{
    private readonly CraftService _service;
    private readonly Func<string?,BitmapSource?> _icons;
    private readonly long? _craftId;
    private readonly Action<RecipeCategoryAssignment> _saved;
    private RecipeCategoryAssignment _original,_assigned;
    private RecipeCategoryEditorCatalog _catalog;
    private RecipeCategoryNode? _selected;
    private readonly Pane[] _categories=new Pane[4];
    private readonly Pane _crafts;
    private readonly Button[] _add=new Button[4];
    private readonly TextBox[] _names=new TextBox[4];
    private readonly List<ToggleButton> _professionButtons=[];
    private readonly HashSet<long> _professions=[];
    private readonly HashSet<(int,long)> _recent=[];
    private readonly TextBlock _status=new() { Margin=new Thickness(4),TextWrapping=TextWrapping.Wrap };
    private readonly TextBlock _assignment=new() { Margin=new Thickness(4),TextWrapping=TextWrapping.Wrap };
    private readonly Button _use,_apply,_revert;
    private bool _all,_setting,_selecting;
    private long _temporary=-1;
    private Dictionary<(int,long),long> _counts=[];
    private readonly bool _folio;
    private List<RecipeCategoryNode> _folioOriginal=[];
    private bool Dirty=>(_folio&&!_catalog.Nodes.SequenceEqual(_folioOriginal))||_catalog.Nodes.Any(n=>n.IsNew)||_assigned!=_original;
    private sealed class ColorConverter : IMultiValueConverter
    {
        public object Convert(object[] values,Type targetType,object parameter,CultureInfo culture)
            =>values.Length>1&&values[1] is ListView list?list.TryFindResource(values[0] is true?"Theme.Success":"Theme.Text")??Binding.DoNothing:Binding.DoNothing;
        public object[] ConvertBack(object value,Type[] targetTypes,object parameter,CultureInfo culture)=>throw new NotSupportedException();
    }
    private sealed class IconConverter(Func<string?,BitmapSource?> icons) : IValueConverter
    {
        public object? Convert(object value,Type targetType,object parameter,CultureInfo culture)=>icons(value as string);
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>throw new NotSupportedException();
    }
    private sealed class Pane
    {
        public int Limit=500;
        public int Total;
        public readonly DockPanel Root=new() { Margin=new Thickness(4) };
        public readonly ListView List=new() { HorizontalContentAlignment=HorizontalAlignment.Stretch };
        public readonly TextBox Query=new() { MinHeight=26,VerticalContentAlignment=VerticalAlignment.Center };
        public readonly TextBlock Count=new() { Margin=new Thickness(2,4,2,0) };
        public Pane(Window owner,string title,Action changed)
        {
            var top=new StackPanel();top.Children.Add(new TextBlock { Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,5) });
            var bar=new DockPanel { Margin=new Thickness(0,0,0,6) };var clear=new Button { Content="X",Width=24,Padding=new Thickness(0),ToolTip=UiText.Get("Crafts.ClearCategorySearch") };
            clear.Click+=(_,_)=>Query.Clear();DockPanel.SetDock(clear,Dock.Right);bar.Children.Add(clear);bar.Children.Add(Query);top.Children.Add(bar);
            DockPanel.SetDock(top,Dock.Top);Root.Children.Add(top);DockPanel.SetDock(Count,Dock.Bottom);Root.Children.Add(Count);Root.Children.Add(List);
            VirtualizingPanel.SetIsVirtualizing(List,true);VirtualizingPanel.SetIsVirtualizingWhenGrouping(List,true);VirtualizingPanel.SetVirtualizationMode(List,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(List,true);
            List.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{if(e.VerticalChange>0&&e.VerticalOffset+e.ViewportHeight>=e.ExtentHeight-10&&Limit<Total){Limit+=500;changed();}}));
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };timer.Tick+=(_,_)=>{timer.Stop();changed();};Query.TextChanged+=(_,_)=>{Limit=500;timer.Stop();timer.Start();};owner.Closed+=(_,_)=>timer.Stop();Root.Unloaded+=(_,_)=>timer.Stop();
        }
    }
    public CategoryEditorWindow(CraftService service,Func<string?,BitmapSource?> icons,long? craftId,long skillId,RecipeCategoryAssignment initial,Action<RecipeCategoryAssignment> saved,bool folio=false)
    {
        _folio=folio;_service=service;_icons=icons;_craftId=craftId;_saved=saved;_original=craftId is { } id?service.GetRecipeCategoryAssignment(id):initial;_assigned=initial;
        _catalog=service.GetRecipeCategoryEditorCatalog();_folioOriginal=_catalog.Nodes.ToList();_professions.Add(service.GetSkillProfession(skillId));
        Title=UiText.Get("Crafts.EditRecipeCategoriesTitle");Width=1480;Height=760;MinWidth=1120;MinHeight=560;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel { Margin=new Thickness(10) };Content=root;
        var top=new DockPanel { Margin=new Thickness(4,0,4,8) };DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(new TextBlock { Text=UiText.Get("Crafts.RecipeCategoriesHeading"),FontSize=17,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,16,0) });
        var professions=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right };top.Children.Add(professions);
        var allProfessions = Button(UiText.Get("Crafts.SelectAllProfessions"), () => SetProfessions(true));
        AutomationProperties.SetAutomationId(allProfessions, "CategoryEditorSelectAllProfessions");
        professions.Children.Add(allProfessions);professions.Children.Add(Button(UiText.Get("Crafts.DeselectAllProfessions"),()=>SetProfessions(false)));
        foreach(var p in _catalog.Professions)
        {
            var icon=icons(p.IconFilename);var toggle=new ToggleButton { Tag=p.Id,IsChecked=_professions.Contains(p.Id),ToolTip=p.Name,MinWidth=28,Height=28,Padding=new Thickness(0),Margin=new Thickness(2) };
            toggle.SetResourceReference(StyleProperty,"Theme.CompactFilterToggle");toggle.Content=icon is null?new TextBlock { Text=p.Name,FontSize=10 }:new Image { Source=icon,Width=26,Height=26 };
            toggle.Checked+=(_,_)=>ChangeProfessions();toggle.Unchecked+=(_,_)=>ChangeProfessions();_professionButtons.Add(toggle);professions.Children.Add(toggle);
        }
        var footer=new DockPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var buttons=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right };DockPanel.SetDock(buttons,Dock.Bottom);footer.Children.Add(buttons);
        _use=Button(UiText.Get("Crafts.AssignSelectedRecipeCategory"),UseCategory);
        AutomationProperties.SetAutomationId(_use, "CategoryEditorUseCategory");
        buttons.Children.Add(_use);
        var clearAssignment = Button(UiText.Get("Crafts.ClearRecipeCategoryAssignment"),()=>{_assigned=new();State();});
        buttons.Children.Add(clearAssignment);
        _apply=Button(UiText.Get("Common.Apply"),Apply);
        AutomationProperties.SetAutomationId(_apply, "CategoryEditorApply");
        _revert=Button(UiText.Get("Crafts.RevertRecipeEdits"),Revert);buttons.Children.Add(_apply);buttons.Children.Add(_revert);
        if(!folio)
        {
            var close = Button(UiText.Get("Common.Close"), Close);
            AutomationProperties.SetAutomationId(close, "CategoryEditorClose");
            buttons.Children.Add(close);
        }
        if(folio){_use.Visibility=Visibility.Collapsed;clearAssignment.Visibility=Visibility.Collapsed;buttons.Children.Insert(0,Button(UiText.Get("Crafts.RenameRecipeCategory"),RenameCategory));buttons.Children.Insert(1,Button(UiText.Get("Common.Remove"),RemoveCategory));buttons.Children.Insert(2,Button(UiText.Get("Crafts.MoveRecipeCategoryUp"),()=>MoveCategory(-1)));buttons.Children.Insert(3,Button(UiText.Get("Crafts.MoveRecipeCategoryDown"),()=>MoveCategory(1)));}
        var info=new StackPanel();info.Children.Add(_assignment);info.Children.Add(_status);footer.Children.Add(info);
        var grid=new Grid();root.Children.Add(grid);for(int i=0;i<4;i++)grid.ColumnDefinitions.Add(new() { Width=new GridLength(1,GridUnitType.Star),MinWidth=160 });grid.ColumnDefinitions.Add(new() { Width=new GridLength(1.6,GridUnitType.Star),MinWidth=240 });
        for(int i=0;i<4;i++)
        {
            int level=i;var pane=new Pane(this,UiText.Format("Crafts.RecipeCategoryLevelHeading", "ABCD"[i]),()=>Run(RefreshRows));_categories[i]=pane;pane.List.Name=$"Category{"ABCD"[i]}Results";pane.Query.Name=$"Category{"ABCD"[i]}Search";
            Columns(pane.List,false);ScrollViewer.SetHorizontalScrollBarVisibility(pane.List,ScrollBarVisibility.Disabled);var create=new DockPanel { Margin=new Thickness(0,5,0,0) };
            var add=Button($"+ {"ABCD"[i]}",()=>AddCategory(level));_add[i]=add;DockPanel.SetDock(add,Dock.Right);create.Children.Add(add);
            var name=new TextBox { MinHeight=24,MaxLength=255,VerticalContentAlignment=VerticalAlignment.Center,ToolTip=UiText.Format("Crafts.NewRecipeCategoryNameHint", "ABCD"[i]),Name=$"NewCategory{"ABCD"[i]}Name" };_names[i]=name;create.Children.Add(name);
            DockPanel.SetDock(create,Dock.Bottom);pane.Root.Children.Insert(pane.Root.Children.Count-1,create);Grid.SetColumn(pane.Root,i);grid.Children.Add(pane.Root);
            pane.List.SelectionChanged+=(_,_)=> { if(!_selecting&&pane.List.SelectedItem is CategoryEditorRow row)Run(()=>Select(row.Node,pane.List)); };
            if(i>0)
            {
                var header=new FrameworkElementFactory(typeof(TextBlock));header.SetBinding(TextBlock.TextProperty,new Binding("Name"));header.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Name"));header.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);header.SetValue(FrameworkElement.MarginProperty,new Thickness(2,8,2,3));header.SetValue(TextBlock.FontSizeProperty,11d);header.SetBinding(FrameworkElement.MaxWidthProperty,new Binding("ActualWidth") { Source=pane.List });
                header.SetResourceReference(TextBlock.ForegroundProperty,"Theme.TextDim");pane.List.GroupStyle.Add(new() { HeaderTemplate=new DataTemplate { VisualTree=header },ContainerStyle=TryFindResource("Theme.ColumnListGroup") as Style });
            }
        }
        _crafts=new(this,UiText.Get("Crafts.RecipesInSelectedCategoryHeading"),()=>Run(RefreshCrafts));_crafts.List.Name="CategoryCraftResults";Columns(_crafts.List,true);Grid.SetColumn(_crafts.Root,4);grid.Children.Add(_crafts.Root);
        _selected=initial.D is { } d?_catalog.Nodes.FirstOrDefault(n=>n.Level==3&&n.Id==d):initial.C is { } c?_catalog.Nodes.FirstOrDefault(n=>n.Level==2&&n.Id==c):null;
        if(folio)SetProfessions(true);
        RefreshRows();State();
        Closing+=(_,e)=>{if(Dirty&&MessageBox.Show(this,UiText.Get("Crafts.DiscardRecipeCategoryChangesPrompt"),UiText.Get("Crafts.EditRecipeCategoriesTitle"),MessageBoxButton.OKCancel)!=MessageBoxResult.OK)e.Cancel=true;};
    }
    private Button Button(string text,Action action)
    {
        var button=new Button { Content=text,MinHeight=26,Padding=new Thickness(7,3,7,3),Margin=new Thickness(2) };button.Click+=(_,_)=>Run(action);return button;
    }
    private void Run(Action action){try{action();}catch(Exception ex){_status.Text=ex.Message;}}
    private static DataTemplate Text(string path)
    {
        var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new Binding(path));text.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);text.SetValue(FrameworkElement.MarginProperty,new Thickness(2,1,2,1));text.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);return new() { VisualTree=text };
    }
    private void Columns(ListView list,bool craft)
    {
        var view=new GridView { AllowsColumnReorder=false };list.View=view;
        var style=new Style(typeof(ListViewItem),TryFindResource("Theme.ColumnListItem") as Style);
        if(!craft)
        {
            var color=new MultiBinding { Converter=new ColorConverter() };color.Bindings.Add(new Binding("Related"));color.Bindings.Add(new Binding { RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ListView),1) });style.Setters.Add(new Setter(ForegroundProperty,color));style.Setters.Add(new Setter(ToolTipProperty,new Binding("PathLabel")));
        }
        else style.Setters.Add(new Setter(ToolTipProperty,new Binding("Id") { StringFormat=UiText.Get("Crafts.RecipeNumberLabel") }));
        list.ItemContainerStyle=style;view.Columns.Add(new() { Header=UiText.Get("Common.Id"),Width=48,CellTemplate=Text("Id") });
        if(craft)
        {
            var crop=new FrameworkElementFactory(typeof(Border));crop.SetValue(FrameworkElement.WidthProperty,32d);crop.SetValue(FrameworkElement.HeightProperty,22d);crop.SetValue(UIElement.ClipToBoundsProperty,true);
            var image=new FrameworkElementFactory(typeof(Image));image.SetValue(Image.WidthProperty,32d);image.SetValue(Image.HeightProperty,32d);image.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);image.SetBinding(Image.SourceProperty,new Binding("IconFilename") { Converter=new IconConverter(_icons) });crop.AppendChild(image);view.Columns.Add(new() { Header=UiText.Get("Crafts.RecipeIconColumnHeading"),Width=36,CellTemplate=new DataTemplate { VisualTree=crop } });
        }
        var name=new GridViewColumn { Header=UiText.Get("Common.Name"),Width=100,CellTemplate=Text("Name") };view.Columns.Add(name);if(!craft)view.Columns.Add(new() { Header=UiText.Get("Crafts.RecipeListHeading"),Width=48,CellTemplate=Text("CraftCount") });
        list.SizeChanged+=(_,_)=>name.Width=Math.Max(60,list.ActualWidth-view.Columns.Where(c=>c!=name).Sum(c=>c.Width)-28);
    }
    private void SetProfessions(bool all)
    {
        _setting=true;foreach(var button in _professionButtons)button.IsChecked=all;_setting=false;_all=all;_professions.Clear();if(all)_professions.UnionWith(_catalog.Professions.Select(p=>p.Id));RefreshRows();
    }
    private void ChangeProfessions()
    {
        if(_setting)return;_all=false;_professions.Clear();_professions.UnionWith(_professionButtons.Where(b=>b.IsChecked==true).Select(b=>(long)b.Tag));Run(RefreshRows);
    }
    private string Path(RecipeCategoryNode node)=>string.Join(" / ",_catalog.Family(node).Select(n=>$"{n.Name} [{"ABCD"[n.Level]} #{n.Id}]"));
    private void RefreshRows()
    {
        _counts=_catalog.Crafts.SelectMany(c=>Enumerable.Range(0,4).Where(l=>c.Path.At(l) is not null).Select(l=>(Level:l,Id:c.Path.At(l)!.Value))).GroupBy(p=>p).ToDictionary(g=>g.Key,g=>(long)g.Count());
        var allowed=_catalog.Crafts.Where(c=>_all||_professions.Contains(c.ProfessionId)).SelectMany(c=>Enumerable.Range(0,4).Where(l=>c.Path.At(l) is not null).Select(l=>(l,c.Path.At(l)!.Value))).ToHashSet();
        _selecting=true;
        try
        {
            for(int level=0;level<4;level++)
            {
                var pane=_categories[level];var query=pane.Query.Text.Trim();var previous=pane.List.SelectedItem as CategoryEditorRow;
                var rows=_catalog.Nodes.Where(n=>n.Level==level&&(_all||allowed.Contains((n.Level,n.Id))||n.IsNew||_recent.Contains((n.Level,n.Id)))&&(query.Length==0||n.Id.ToString()==query||n.Name.Contains(query,StringComparison.OrdinalIgnoreCase)))
                    .Select(n=>new CategoryEditorRow(n,_counts.GetValueOrDefault((n.Level,n.Id)),n.Level==0?"":string.Join(" / ",_catalog.Family(n).SkipLast(1).Reverse().Select(p=>$"{"ABCD"[p.Level]}: {p.Name} (#{p.Id})")),Path(n),string.Join("/",_catalog.Family(n).Select(p=>$"{p.Order:D12}:{p.Id:D12}")))).OrderBy(r=>r.SortKey).ToList();
                pane.Total=rows.Count;rows=rows.Take(pane.Limit).ToList();
                var view=new ListCollectionView(rows);if(level>0)view.GroupDescriptions.Add(new PropertyGroupDescription("ParentLabel"));pane.List.ItemsSource=view;
                pane.List.SelectedItem=_selected?.Level==level?rows.FirstOrDefault(r=>r.Id==_selected.Id):previous is null?null:rows.FirstOrDefault(r=>r.Id==previous.Id);pane.Count.Text=UiText.Format("Crafts.RecipeCategoryResultCount", rows.Count, _catalog.Nodes.Count(n=>n.Level==level));
            }
        }
        finally{_selecting=false;}
        Highlight();RefreshCrafts();State();
    }
    private void Select(RecipeCategoryNode node,ListView list)
    {
        _selecting=true;try{foreach(var pane in _categories)if(pane.List!=list)pane.List.SelectedItem=null;}finally{_selecting=false;}
        _selected=node;Highlight();RefreshCrafts();State();
    }
    private void Highlight()
    {
        foreach(var pane in _categories)foreach(var row in pane.List.Items.Cast<CategoryEditorRow>())row.Related=_selected is not null&&_catalog.Related(_selected,row.Node);
    }
    private void RefreshCrafts()
    {
        var query=_crafts.Query.Text.Trim();var node=_selected;
        var rows=node is null?[]:_catalog.Crafts.Where(c=>c.Path.At(node.Level)==node.Id&&(_all||_professions.Contains(c.ProfessionId))&&(query.Length==0||c.Id.ToString()==query||c.Name.Contains(query,StringComparison.OrdinalIgnoreCase))).ToList();
        _crafts.Total=rows.Count;_crafts.List.ItemsSource=rows.Take(_crafts.Limit).ToList();_crafts.Count.Text=UiText.Format("Crafts.RecipeCategoryResultCount", Math.Min(rows.Count,_crafts.Limit), rows.Count);
    }
    private RecipeCategoryNode? SelectedParent(int level)=>level==0||_selected is null?null:_catalog.Family(_selected).FirstOrDefault(n=>n.Level==level-1);
    private void AddCategory(int level)
    {
        var name=_names[level].Text.Trim();if(name.Length==0)throw new ArgumentException(UiText.Get("Crafts.EnterRecipeCategoryName"));var parent=SelectedParent(level);if(level>0&&parent is null)throw new InvalidOperationException(UiText.Format("Crafts.ChooseRecipeCategoryParentRequired", "ABCD"[level-1]));
        var order=_catalog.Nodes.Where(n=>n.Level==level&&n.ParentId==parent?.Id).Select(n=>n.Order).DefaultIfEmpty(0).Max()+1;
        var node=new RecipeCategoryNode(level,_temporary--,parent?.Id,name,order,true);_catalog.Nodes.Add(node);_categories[level].Limit=Math.Max(500,((_catalog.Nodes.Count(n=>n.Level==level)+499)/500)*500);_names[level].Clear();_selected=node;RefreshRows();
        _categories[level].List.SelectedItem=_categories[level].List.Items.Cast<CategoryEditorRow>().First(r=>r.Id==node.Id);
    }
    private void UseCategory()
    {
        if(_selected is not { Level:>=2 } node)return;var family=_catalog.Family(node);_assigned=new(family.FirstOrDefault(n=>n.Level==2)?.Id,node.Level==3?node.Id:null);State();
    }
    private string AssignmentText()=>_assigned.D is { } d&&_catalog.Nodes.FirstOrDefault(n=>n.Level==3&&n.Id==d) is { } dn?Path(dn):_assigned.C is { } c&&_catalog.Nodes.FirstOrDefault(n=>n.Level==2&&n.Id==c) is { } cn?Path(cn):UiText.Get("Crafts.NoRecipeCategory");
    private void State()
    {
        _use.IsEnabled=_selected is { Level:>=2 };_apply.IsEnabled=Dirty;_revert.IsEnabled=Dirty;
        for(int i=0;i<4;i++){_add[i].IsEnabled=i==0||SelectedParent(i) is not null;_add[i].ToolTip=i==0?UiText.Get("Crafts.AddRootRecipeCategory"):SelectedParent(i) is { } parent?UiText.Format("Crafts.AddRecipeCategoryUnderParent", Path(parent)):UiText.Format("Crafts.SelectRecipeCategoryParentHint", "ABCD"[i-1]);}
        _assignment.Text=_folio?UiText.Get("Crafts.FolioCategoryEditHint"):UiText.Get("Crafts.RecipeCategoryLabelPrefix")+AssignmentText();_status.Text=(Dirty?UiText.Get("Crafts.UnappliedRecipeCategoryChangesStatus"):UiText.Get("Crafts.RecipeCategoryChangesSavedStatus"))+(_folio?UiText.Get("Crafts.FolioCategoryEditHelp"):_craftId is null?UiText.Get("Crafts.NewRecipeCategoryDraftHelp"):UiText.Get("Crafts.AssignRecipeCategoryHelp"));
    }
    private void Apply()
    {
        var additions=_catalog.Nodes.Where(n=>n.IsNew).ToList();var selected=_selected;
        var result=_service.ApplyRecipeCategories(_craftId,_original,_assigned,additions,_folio?_folioOriginal:null,_folio?_catalog.Nodes:null);_assigned=_original=result.Assignment;_saved(_assigned);
        foreach(var node in additions)_recent.Add((node.Level,result.NewIds[node.Id]));_catalog=_service.GetRecipeCategoryEditorCatalog();_folioOriginal=_catalog.Nodes.ToList();
        _selected=selected is null?null:_catalog.Nodes.FirstOrDefault(n=>n.Level==selected.Level&&n.Id==result.NewIds.GetValueOrDefault(selected.Id,selected.Id));RefreshRows();
    }
    private void Revert()
    {
        _assigned=_original=_craftId is { } id?_service.GetRecipeCategoryAssignment(id):_original;_catalog=_service.GetRecipeCategoryEditorCatalog();_folioOriginal=_catalog.Nodes.ToList();_recent.Clear();
        _selected=_assigned.D is { } d?_catalog.Nodes.FirstOrDefault(n=>n.Level==3&&n.Id==d):_assigned.C is { } c?_catalog.Nodes.FirstOrDefault(n=>n.Level==2&&n.Id==c):null;_saved(_assigned);RefreshRows();
    }
}
