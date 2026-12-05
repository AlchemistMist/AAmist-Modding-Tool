// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;

namespace MistApp.Equipment;

/// <summary>Shared shell for Folders/Piece info/Affix search, results, and previews.</summary>
public sealed class AssetManagerColumns : Grid
{
    public AssetManagerColumns()
    {
        ColumnDefinitions.Add(new() { Width = new GridLength(235), MinWidth = 145 });
        ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        ColumnDefinitions.Add(new() { Width = new GridLength(3, GridUnitType.Star), MinWidth = 320 });
        ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star), MinWidth = 255 });
        foreach (var column in new[] { 1, 3 })
        {
            var splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch };
            SetColumn(splitter, column);
            Children.Add(splitter);
        }
    }
}

internal static class AssetManagerPreviewLayout
{
    public static void Attach(Expander upper, Expander lower, GridSplitter splitter,
        RowDefinition upperRow, RowDefinition splitterRow, RowDefinition lowerRow)
    {
        var upperMinimum = upperRow.MinHeight;
        var lowerMinimum = lowerRow.MinHeight;
        var splitterHeight = splitterRow.Height;
        var upperShare = upperRow.Height;
        var lowerShare = lowerRow.Height;
        var split = upper.IsExpanded && lower.IsExpanded;

        upper.Expanded += Change;
        upper.Collapsed += Change;
        lower.Expanded += Change;
        lower.Collapsed += Change;

        void Change(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(sender, e.OriginalSource)) return;
            if (split)
            {
                upperShare = upperRow.Height;
                lowerShare = lowerRow.Height;
            }
            split = upper.IsExpanded && lower.IsExpanded;
            upperRow.MinHeight = split ? upperMinimum : 0;
            lowerRow.MinHeight = split ? lowerMinimum : 0;
            var fill = new GridLength(1, GridUnitType.Star);
            upperRow.Height = split ? upperShare : upper.IsExpanded ? fill : GridLength.Auto;
            lowerRow.Height = split ? lowerShare : lower.IsExpanded ? fill : GridLength.Auto;
            splitter.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
            splitterRow.Height = split ? splitterHeight : new GridLength(0);
        }
    }
}
