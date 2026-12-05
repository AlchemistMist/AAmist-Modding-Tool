// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistModules.Contracts;

namespace MistApp.Shell;

/// <summary>Browse curated PNG cards from the game data directory.</summary>
public sealed class NpcCardsView : Grid, IDataWindowSessionContent
{
    private readonly ListBox list;
    private readonly Image picture;
    private readonly ScrollViewer scroll;
    private readonly Button sizeButton;
    private bool fitWidth = true;
    public NpcCardsView(string directory)
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(275) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        list = new ListBox { Margin = new Thickness(5), DisplayMemberPath = nameof(Card.Label) };
        picture = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var status = new TextBlock { Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
        sizeButton = new Button { Content = UiText.Get("Npcs.CardsShowActualSize"), Margin = new Thickness(5), Padding = new Thickness(10, 4, 10, 4) };
        var toolbar = new DockPanel();
        DockPanel.SetDock(sizeButton, Dock.Right);
        toolbar.Children.Add(sizeButton);
        toolbar.Children.Add(status);
        var panel = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        panel.Children.Add(toolbar);
        scroll = new ScrollViewer { Content = picture, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(scroll);
        SetColumn(panel, 1);
        Children.Add(list);
        Children.Add(panel);
        var cards = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.png", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(p => new Card(Path.GetFileNameWithoutExtension(p).Replace('_', ' '), p, Path.GetFileName(Path.GetDirectoryName(p)) ?? UiText.Get("Npcs.CardsDefaultCategory"))).ToArray()
            : [];
        list.ItemsSource = cards;
        list.SelectionChanged += (_, _) =>
        {
            picture.Source = null;
            if (list.SelectedItem is not Card card) return;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(card.Path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                picture.Source = bitmap;
                status.Text = card.Name;
                scroll.ScrollToTop();
                scroll.ScrollToLeftEnd();
                UpdateWidth();
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException)
            { status.Text = UiText.Format("Npcs.CardsOpenFailed", ex.Message); }
        };
        scroll.SizeChanged += (_, _) => UpdateWidth();
        scroll.ScrollChanged += (_, args) => { if (args.ViewportWidthChange != 0) UpdateWidth(); };
        sizeButton.Click += (_, _) => { fitWidth = !fitWidth; UpdateWidth(); };
        if (cards.Length > 0) list.SelectedIndex = 0;
        else status.Text = UiText.Format("Npcs.CardsNoneInDirectory", directory);
    }
    private void UpdateWidth()
    {
        sizeButton.Content = fitWidth ? UiText.Get("Npcs.CardsShowActualSize") : UiText.Get("Npcs.CardsFitToWidth");
        picture.Width = fitWidth ? Math.Max(1, scroll.ViewportWidth - 4) : (picture.Source as BitmapSource)?.PixelWidth ?? double.NaN;
    }
    public string CaptureState() => JsonSerializer.Serialize(new State((list.SelectedItem as Card)?.Path, fitWidth));
    public void RestoreState(string state)
    {
        var saved = JsonSerializer.Deserialize<State>(state);
        if (saved is null) return;
        fitWidth = saved.FitWidth;
        if (saved.Path is not null && list.ItemsSource is IEnumerable<Card> cards)
            list.SelectedItem = cards.FirstOrDefault(c => string.Equals(c.Path, saved.Path, StringComparison.OrdinalIgnoreCase)) ?? list.SelectedItem;
        UpdateWidth();
    }
    public bool CanClose() => true;
    private sealed record Card(string Name, string Path, string Category)
    {
        public string Label => (Category.StartsWith("01 ", StringComparison.Ordinal) ? UiText.Get("Npcs.CardsZoneCategory") : Category.StartsWith("02 ", StringComparison.Ordinal) ? UiText.Get("Npcs.CardsGroupCategory") : Category) + "  |  " + Name;
    }
    private sealed record State(string? Path, bool FitWidth);
}
