// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class EquipmentCraftingView
{
    private TabControl _workTabs = null!;
    private TabItem _recipeTab = null!;
    private readonly Dictionary<long, EquipmentSetEditor> _setEditors = [];
    private bool _navigatorCollapsed, _switchingWorkspace;
    private TabItem? _lastWorkspaceTab;
    private Action<long>? _setPickAction;
    public static readonly DependencyProperty WorkspaceHeaderInsetProperty = DependencyProperty.Register(nameof(WorkspaceHeaderInset), typeof(Thickness), typeof(EquipmentCraftingView), new PropertyMetadata(new Thickness(312, 0, 0, 0)));
    public static readonly DependencyProperty WorkspaceContentInsetProperty = DependencyProperty.Register(nameof(WorkspaceContentInset), typeof(Thickness), typeof(EquipmentCraftingView), new PropertyMetadata(new Thickness(312, 0, 0, 0)));
    public Thickness WorkspaceHeaderInset { get => (Thickness)GetValue(WorkspaceHeaderInsetProperty); set => SetValue(WorkspaceHeaderInsetProperty, value); }
    public Thickness WorkspaceContentInset { get => (Thickness)GetValue(WorkspaceContentInsetProperty); set => SetValue(WorkspaceContentInsetProperty, value); }
    private double _lastSearchWidth = 300;
    private GridSplitter _searchSplitter = null!;
    private Button _searchToggle = null!;
    public sealed record SetPreviewRow(string Name, int Level, System.Windows.Media.Imaging.BitmapSource? Icon);
    private void UpdateWorkspaceInsets(bool visible)
    {
        WorkspaceHeaderInset = new Thickness(_lastSearchWidth + 12, 0, 0, 0);
        WorkspaceContentInset = new Thickness(visible ? _lastSearchWidth + 12 : 0, 0, 0, 0);
        if (_searchToggle is not null) { _searchToggle.Margin = new Thickness(_lastSearchWidth - 28, 0, 0, 0); _searchToggle.Content = visible ? "<" : ">"; _searchToggle.ToolTip = visible ? UiText.Get("Crafts.HideRecipeSearchPanel") : UiText.Get("Crafts.ShowRecipeSearchPanel"); }
    }
    private static ControlTemplate WorkspaceTemplate() => (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:local="clr-namespace:MistModules.Crafts.Layout;assembly=MistModules.Crafts"
                         TargetType="{x:Type TabControl}">
            <Grid>
                <Grid.RowDefinitions><RowDefinition Height="32"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                <TabPanel IsItemsHost="True" Margin="{Binding WorkspaceHeaderInset, RelativeSource={RelativeSource AncestorType={x:Type local:EquipmentCraftingView}}}" VerticalAlignment="Top"/>
                <ContentPresenter x:Name="PART_SelectedContentHost" Grid.Row="1" ContentSource="SelectedContent"
                                  Margin="{Binding WorkspaceContentInset, RelativeSource={RelativeSource AncestorType={x:Type local:EquipmentCraftingView}}}"/>
            </Grid>
        </ControlTemplate>
        """);
    public static readonly DependencyProperty NavigatorContentVisibilityProperty = DependencyProperty.Register(nameof(NavigatorContentVisibility), typeof(Visibility), typeof(EquipmentCraftingView), new PropertyMetadata(Visibility.Visible));
    public Visibility NavigatorContentVisibility { get => (Visibility)GetValue(NavigatorContentVisibilityProperty); set => SetValue(NavigatorContentVisibilityProperty, value); }
    private static ControlTemplate NavigatorTemplate() => (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:local="clr-namespace:MistModules.Crafts.Layout;assembly=MistModules.Crafts" TargetType="{x:Type TabControl}">
            <Grid>
                <Grid.RowDefinitions><RowDefinition Height="32"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                <TabPanel IsItemsHost="True" VerticalAlignment="Top" Margin="0,0,28,0"/>
                <Border Grid.Row="1" Background="{DynamicResource Theme.Background}"
                        Visibility="{Binding NavigatorContentVisibility, RelativeSource={RelativeSource AncestorType={x:Type local:EquipmentCraftingView}}}">
                    <ContentPresenter x:Name="PART_SelectedContentHost" ContentSource="SelectedContent"/>
                </Border>
            </Grid>
        </ControlTemplate>
        """);
    private void SetNavigatorVisible(bool visible)
    {
        if (_navigation is null) return;
        if (!visible && NavigatorContentVisibility == Visibility.Visible && _navigatorColumn.ActualWidth >= 260) _lastSearchWidth = _navigatorColumn.ActualWidth;
        NavigatorContentVisibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _navigation.Visibility = Visibility.Visible;
        Grid.SetColumnSpan(_navigation, visible ? 1 : 3);
        _navigation.Width = visible ? double.NaN : _lastSearchWidth;
        _navigation.Height = visible ? double.NaN : 32;
        _navigation.HorizontalAlignment = visible ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        _navigation.VerticalAlignment = visible ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        _navigatorColumn.MinWidth = visible ? 260 : 0; _navigatorColumn.Width = new GridLength(visible ? _lastSearchWidth : 0);
        if (_searchSplitter is not null) _searchSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        UpdateWorkspaceInsets(visible);
    }
    private void OpenSetWorkspace(EquipmentSet set, EquipmentSetEditor.SavedBoard? saved = null)
    {
        Commit(); foreach (var openBoard in _setEditors.Values) openBoard.Commit(); Stash();
        if (!_setEditors.TryGetValue(set.Id, out var board))
        {
            board = new EquipmentSetEditor(set, _sets, _service, _icons, (title, action) =>
            {
                _setPickAction = action; _assigningSlot = false; _pickerTitle.Text = title;
                ShowItemsTab(); UpdateActions();
            }, saved);
            board.SelectedTargetChanged += () => { _setPickAction = null; UpdateActions(); };
            _setEditors.Add(set.Id, board);
            var tab = new TabItem { Tag = set.Id, Content = board };
            var header = new StackPanel { Orientation = Orientation.Horizontal }; header.Children.Add(new TextBlock { Text = set.Name, VerticalAlignment = VerticalAlignment.Center });
            var close = new Button { Content = "x", Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(8, 0, 0, 0), ToolTip = UiText.Get("Crafts.CloseArmourSetTab") };
            close.Click += (_, _) => Run(() => { board.Commit(); if (board.HasChanges) throw new InvalidOperationException(UiText.Get("Crafts.ResolveArmourSetDraftsBeforeClosing")); _setEditors.Remove(set.Id); _workTabs.Items.Remove(tab); });
            header.Children.Add(close); tab.Header = header; _workTabs.Items.Add(tab);
        }
        _workTabs.SelectedItem = _workTabs.Items.Cast<TabItem>().First(t => t.Tag is long id && id == set.Id);
    }
}
