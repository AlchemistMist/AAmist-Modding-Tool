// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentSetEditor
{
    private UIElement RecipeInfo(Entry entry, Action refresh)
    {
        var values = entry.Other.First(r => r.Table == "crafts").Values;
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4) };
        var enabled = new CheckBox { Content = UiText.Get("Crafts.RecipeEnabledCheckbox"), IsChecked = CraftField.Format(values.GetValueOrDefault("enable")) is "t" or "1" or "True", Margin = new Thickness(0,4,0,4) };
        enabled.Click += (_, _) => Run(() => { values["enable"] = enabled.IsChecked == true ? "t" : "f"; refresh(); }); panel.Children.Add(enabled);
        panel.Children.Add(new TextBlock { Text = UiText.Get("Crafts.RecipeCategoryHeading"), Margin = new Thickness(0,4,0,2) });
        var options = _service.GetRecipeCategories();
        long? Id(string key) => long.TryParse(CraftField.Format(values.GetValueOrDefault(key)), out var id) && id > 0 ? id : null;
        var currentCategory = Id("craft_d_category_id") is { } d ? options.FirstOrDefault(o => o.D == d) : options.FirstOrDefault(o => o.D is null && o.C == Id("craft_c_category_id"));
        panel.Children.Add(new TextBlock { Text = currentCategory?.Name ?? UiText.Get("Crafts.NoRecipeCategory"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = UiText.Get("Crafts.RecipeWorkbenchesHeading"), Margin = new Thickness(0,12,0,2) });
        var destinations = _service.GetCraftPackDestinations(entry.Original.IsNew ? null : entry.Original.Id, entry.PendingPacks);
        if(destinations.Count==0)panel.Children.Add(new TextBlock { Text=UiText.Get("Crafts.RecipeHasNoCraftPackWorkbenches"),TextWrapping=TextWrapping.Wrap });
        else
        {
            var benches=new DataGrid { Name="RecipeWorkbenchList",ItemsSource=destinations,AutoGenerateColumns=false,IsReadOnly=true,
                CanUserAddRows=false,CanUserDeleteRows=false,CanUserResizeRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,
                RowHeight=22,ColumnHeaderHeight=24,MaxHeight=136,GridLinesVisibility=DataGridGridLinesVisibility.None,
                ToolTip=UiText.Get("Crafts.RecipeWorkbenchesViaPacksHint") };
            ScrollViewer.SetVerticalScrollBarVisibility(benches,ScrollBarVisibility.Auto);ScrollViewer.SetHorizontalScrollBarVisibility(benches,ScrollBarVisibility.Disabled);
            benches.Columns.Add(new DataGridTextColumn { Header=UiText.Get("Common.Id"),Width=52,Binding=new System.Windows.Data.Binding("Id") });
            var textStyle=new Style(typeof(TextBlock));textStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));textStyle.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding("Name")));
            var nameColumn=new DataGridTextColumn { Header=UiText.Get("Common.Name"),Width=new DataGridLength(1,DataGridLengthUnitType.Star),Binding=new System.Windows.Data.Binding("Name"),ElementStyle=textStyle };
            benches.Columns.Add(nameColumn);
            benches.SizeChanged+=(_,_)=>nameColumn.Width=new DataGridLength(Math.Max(50,benches.ActualWidth-74));
            panel.Children.Add(benches);
        }
        if (Id("req_doodad_id") is { } required)
            panel.Children.Add(new TextBlock { Text = UiText.Format("Crafts.RequiredWorkbenchIdLabel", required), TextWrapping = TextWrapping.Wrap, ToolTip = UiText.Get("Crafts.RecipeWorkbenchRequirementNotAffectedByPackChanges") });
        if (entry.PendingPacks.Count > 0) panel.Children.Add(new TextBlock { Text = UiText.Format("Crafts.PendingWorkbenchPackAdditions", entry.PendingPacks.Count), TextWrapping = TextWrapping.Wrap });
        long.TryParse(CraftField.Format(values.GetValueOrDefault("skill_id")), out var skillId);
        var records = _service.GetRecipeSkillInfo(skillId);
        var skill = records.FirstOrDefault(r => r.Table == "skills");
        var name = records.Where(r => r.Key.StartsWith("skill-localized:name:")).Select(r => CraftField.Format(r.Values.GetValueOrDefault("en_us"))).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
            ?? (skill is null ? UiText.Get("Crafts.RecipeHasNoAssignedSkill") : CraftField.Format(skill.Values.GetValueOrDefault("name")));
        panel.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,2), ToolTip = UiText.Format("Crafts.RecipeSkillNumberLabel", skillId) });
        if (skill is not null)
        {
            panel.Children.Add(new TextBlock { Text = UiText.Get("Crafts.RecipeSkillLaborPrefix") + CraftField.Format(skill.Values.GetValueOrDefault("consume_lp")) });
            if (_service.GetRecipeSkillCastTime(skillId) is { } time)
                panel.Children.Add(new TextBlock { Text = UiText.Format("Crafts.RecipeSkillCastTimeLabel", time / 1000m), TextWrapping = TextWrapping.Wrap, ToolTip = UiText.Get("Crafts.RecipeSkillCastTimeReadOnlyHint") });
        }
        return panel;
    }

    private void PickSkill(Action<long> selected)
    {
        Commit();
        var dialog = new Window { Title = UiText.Get("Crafts.ChooseRecipeSkillDialogTitle"), Width = 560, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
        var root = new DockPanel { Margin = new Thickness(12) }; dialog.Content = root;
        var query = new TextBox { ToolTip = UiText.Get("Crafts.FindRecipeSkillByNameOrIdHint"), Margin = new Thickness(0,0,0,8) }; DockPanel.SetDock(query,Dock.Top); root.Children.Add(query);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; DockPanel.SetDock(footer,Dock.Bottom); root.Children.Add(footer);
        var rows = new ObservableCollection<CraftSkillOption>(); var list = new ListBox { ItemsSource = rows, DisplayMemberPath = "Display" }; root.Children.Add(list);
        bool more = false;
        void Load(bool reset)
        {
            if (reset) rows.Clear();
            var page = _service.SearchCraftSkills(query.Text, rows.LastOrDefault()?.Id ?? 0);
            foreach (var row in page) rows.Add(row); more = page.Count == 500;
        }
        void Choose() { if (list.SelectedItem is CraftSkillOption row) { selected(row.Id); dialog.Close(); } }
        var choose = Button(UiText.Get("Crafts.UseSelectedRecipeSkill"), Choose); choose.IsEnabled = false; footer.Children.Add(choose);
        footer.Children.Add(Button(UiText.Get("Common.Cancel"), () => dialog.Close()));
        list.SelectionChanged += (_, _) => choose.IsEnabled = list.SelectedItem is CraftSkillOption;
        list.MouseDoubleClick += (_, _) => Run(Choose); list.KeyDown += (_, e) => { if (e.Key == Key.Enter) Run(Choose); };
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (more && e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 3) Run(() => Load(false)); }));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => { timer.Stop(); Run(() => Load(true)); };
        query.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        dialog.Closed += (_, _) => timer.Stop();
        Load(true); dialog.ShowDialog();
    }
}
