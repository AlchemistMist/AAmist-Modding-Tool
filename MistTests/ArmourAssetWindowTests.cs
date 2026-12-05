// Author: AAmistAI
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;
using Microsoft.Data.Sqlite;
using Microsoft.Web.WebView2.Wpf;
using MistApp.Equipment;
using MistCore.Blender;
using MistModules.Contracts;
using MistUi.Blender;
using static MistTests.AssetGalleryScrollTests;

namespace MistTests;

public sealed class ArmourAssetWindowTests
{
    [Fact]
    public void NativeWindowVirtualizesSearchAndStagesGridSwapWithoutRenamingFiles() => OnSta(root =>
    {
        var wearables = Path.Combine(root, "objects", "characters", "wearables", "sets");
        var firstFolder = Directory.CreateDirectory(Path.Combine(wearables, "a", "ar")).FullName;
        var lastFolder = Directory.CreateDirectory(Path.Combine(wearables, "z", "ar")).FullName;
        for (var i = 1; i < 1200; i++) File.WriteAllText(Path.Combine(firstFolder, $"nu_m_ar_plate{i:D4}.cdf"), "");
        var feetFolder = Directory.CreateDirectory(Path.Combine(wearables, "a", "bo")).FullName;
        File.WriteAllText(Path.Combine(feetFolder, "nu_m_bo_plate0002.cdf"), "");
        var destinationFile = Path.Combine(lastFolder, "nu_m_ar_silk1200.cdf");
        File.WriteAllText(destinationFile, "");
        File.WriteAllText(Path.Combine(lastFolder, "ha_m_ar_silk1200.cdf"), "");
        var sourceFile = Path.Combine(firstFolder, "nu_m_ar_plate0001.cdf");
        var catalogue = new LiveWearableCatalogue(root, root);
        using var sessions = new BlenderSessionPool();
        var window = new ArmourAssetWindow(catalogue, new Router(), 1, sessions);
        Show(window, () =>
        {
            var list = (ListBox)window.FindName("WearableRows");
            AssertOneJump(list, item => Assert.Equal("silk1200", Assert.IsType<WearableGridRow>(item).Set.Name));
            var races = (ComboBox)window.FindName("Race");
            Assert.Equal("All", Assert.IsType<WearableBrowserRace>(races.Items[0]).Name);
            Assert.Equal("Nuian", Assert.IsType<WearableBrowserRace>(races.SelectedItem).Name);
            Assert.Null(Find<WebView2>(window));
            var viewer = Find<ScrollViewer>(list)!;
            Assert.False(viewer.IsDeferredScrollingEnabled);
            viewer.ScrollToTop();
            PumpUntil(() => viewer.VerticalOffset == 0);
            var scrollBar = Find<ScrollBar>(viewer, bar => bar.Orientation == Orientation.Vertical)!;
            var track = (Track)scrollBar.Template.FindName("PART_Track", scrollBar);
            var thumb = track.Thumb;
            thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            var drag = new DragDeltaEventArgs(0, track.ActualHeight / 2) { RoutedEvent = Thumb.DragDeltaEvent };
            thumb.RaiseEvent(drag);
            PumpUntil(() => viewer.VerticalOffset > 0); // The thumb has not received DragCompleted yet.
            Assert.True(viewer.VerticalOffset < viewer.ScrollableHeight);
            thumb.RaiseEvent(new DragCompletedEventArgs(0, drag.VerticalChange, false) { RoutedEvent = Thumb.DragCompletedEvent });

            var offset = viewer.VerticalOffset;
            bool SameOffset() => Math.Abs(viewer.VerticalOffset - offset) < 0.001;
            WearableGridRow TopRow() => Assert.IsType<WearableGridRow>(list.Items[(int)viewer.VerticalOffset]);
            var family = TopRow().Set.Id;
            var harani = races.Items.Cast<WearableBrowserRace>().Single(race => race.Code == "ha");
            races.SelectedItem = harani;
            PumpUntil(() => SameOffset() && TopRow().Race == harani);
            Assert.Equal(family, TopRow().Set.Id);
            races.SelectedIndex = 0;
            PumpUntil(() => TopRow() is { ShowRace: true } row && row.Set.Id == family && row.Race == harani);
            races.SelectedItem = harani;
            PumpUntil(() => SameOffset() && !TopRow().ShowRace);
            Assert.Equal(family, TopRow().Set.Id);

            Assert.Null(window.FindName("MaxIcons"));
            var cosplay = Assert.IsType<CheckBox>(window.FindName("CosplayColumn"));
            Assert.False(cosplay.IsEnabled);
            Assert.Equal("Cosplay", cosplay.Content);
            var header = Assert.IsType<Grid>(window.FindName("GridHeader"));
            Assert.Equal(2, header.Children.OfType<TextBlock>().Count(label => label.Text == "Feet"));
            var originalIconSize = window.IconSize;
            var feet = Find<CheckBox>(window, checkbox => Equals(checkbox.Content, "Feet"))!;
            feet.IsChecked = false;
            Assert.Equal(0, header.Children.OfType<TextBlock>().Count(label => label.Text == "Feet"));
            Assert.True(window.IconSize > originalIconSize);
            Assert.Equal(1200, list.Items.Count);
            feet.IsChecked = true;
            Assert.Equal(2, header.Children.OfType<TextBlock>().Count(label => label.Text == "Feet"));
            Assert.Equal(originalIconSize, window.IconSize);

            var blender = (Expander)window.FindName("BlenderPane");
            var texture = (Expander)window.FindName("TexturePane");
            var blenderRow = (RowDefinition)window.FindName("BlenderRow");
            var textureRow = (RowDefinition)window.FindName("TextureRow");
            texture.IsExpanded = false;
            Assert.True(textureRow.Height.IsAuto);
            Assert.True(blenderRow.Height.IsStar);
            blender.IsExpanded = false;
            Assert.True(blenderRow.Height.IsAuto);
            texture.IsExpanded = true;
            Assert.True(textureRow.Height.IsStar);
            blender.IsExpanded = true;
            Assert.Equal(new GridLength(3, GridUnitType.Star), blenderRow.Height);
            Assert.Equal(new GridLength(2, GridUnitType.Star), textureRow.Height);

            var viewport = (BlenderFrameView)window.FindName("Viewport");
            using (var frames = new BlenderFrameChannel())
            {
                viewport.Attach(frames);
                viewport.Visibility = Visibility.Visible;
                window.UpdateLayout();
                var textureHeight = texture.ActualHeight;
                Assert.True(textureHeight >= textureRow.MinHeight);
                viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseDownEvent });
                viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseUpEvent });
                window.UpdateLayout();
                Assert.True(texture.IsExpanded);
                Assert.Equal(textureHeight, texture.ActualHeight);
                viewport.Attach(null);
                viewport.Visibility = Visibility.Hidden;
            }

            var snapshot = catalogue.BrowserSnapshot();
            var source = snapshot.Entries.First();
            var target = snapshot.Entries.Last();
            races.SelectedIndex = 0;
            AssertOneJump(list, item =>
            {
                var last = Assert.IsType<WearableGridRow>(item);
                Assert.Equal(target.Id, last.Set.Id);
                Assert.Equal(snapshot.Races[^1].Code, last.Race.Code);
                Assert.True(last.ShowRace);
            }, 1200 * snapshot.Races.Length);
            var sourceRow = Assert.IsType<WearableGridRow>(list.Items[0]);
            var targetRows = list.Items.Cast<WearableGridRow>().Where(row => row.Set.Id == target.Id).ToArray();
            var targetNuian = targetRows.Single(row => row.Race.Code == "nu");
            var targetHarani = targetRows.Single(row => row.Race.Code == "ha");
            var sourcePiece = source.Pieces.Single();
            var wrongRace = window.StageDropAsync(snapshot.Revision, sourceRow, sourcePiece, targetHarani);
            PumpUntil(() => wrongRace.IsCompleted);
            wrongRace.GetAwaiter().GetResult();
            Assert.False(window.IsStaged(sourcePiece));
            Assert.Equal("Drop onto a row for the same race.", ((TextBlock)window.FindName("Status")).Text);
            var stage = window.StageDropAsync(snapshot.Revision, sourceRow, sourcePiece, targetNuian);
            PumpUntil(() => stage.IsCompleted);
            stage.GetAwaiter().GetResult();
            Assert.True(window.IsStaged(sourcePiece));
            Assert.True(window.IsStaged(target.Pieces.Single(piece => piece.Race == "nu")));
            Assert.True(File.Exists(sourceFile));
            Assert.True(File.Exists(destinationFile));
            Assert.False(File.Exists(Path.Combine(firstFolder, "nu_m_ar_silk1200.cdf")));

            ((TextBox)window.FindName("Query")).Text = "silk1200";
            PumpUntil(() => list.Items.Count == snapshot.Races.Length);
            Assert.Equal(snapshot.Races.Select(race => race.Code), list.Items.Cast<WearableGridRow>().Select(row => row.Race.Code));
            PumpUntil(() => Find<TextBlock>(list, block => block.Text == "Nuian") is not null);
            var raceLabel = Find<TextBlock>(list, block => block.Text == "Nuian")!;
            Assert.Equal("silk1200", Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(raceLabel.Parent).Children[0]).Text);
            races.SelectedIndex = 1;
            PumpUntil(() => list.Items.Count == 1);
            Assert.Equal(target.Id, Assert.IsType<WearableGridRow>(list.Items[0]).Set.Id);
        });
    });

    [Fact]
    public void GridShowsRaceBorderOwnershipAndSavedCommentsInItsHover() => OnSta(root =>
    {
        const string relative = "objects/characters/wearables/sets/plate/ar/";
        var folder = Directory.CreateDirectory(System.IO.Path.Combine(root, relative)).FullName;
        const string pieceOne = "nu_m_ar_plate01.cdf";
        const string pieceTwo = "nu_m_ar_plate02.cdf";
        void Write(string name, string value) => File.WriteAllText(System.IO.Path.Combine(folder, name), value);
        Write(pieceOne, "<CharacterDefinition><Model File='ar_plate01.chr' Material='plate01'/></CharacterDefinition>");
        Write(pieceTwo, "<CharacterDefinition><Model File='ar_plate01.chr' Material='plate02'/></CharacterDefinition>");
        Write("ar_plate01.chr", "model");
        Write("ar_plate01_df.dds", "texture"); Write("ar_plate02_df.dds", "texture");
        Write("plate01.mtl", "<Material><Textures><Texture Map='Diffuse' File='ar_plate01_df.dds'/></Textures></Material>");
        Write("plate02.mtl", "<Material><Textures><Texture Map='Diffuse' File='ar_plate02_df.dds'/></Textures></Material>");
        var appDb = System.IO.Path.Combine(root, "app.sqlite3");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = appDb, Pooling = false }.ToString()))
        {
            db.Open(); using var setup = db.CreateCommand();
            setup.CommandText = """
                CREATE TABLE equipment_annotations(subject_key TEXT PRIMARY KEY,note TEXT,action TEXT);
                CREATE TABLE equipment_baseline(row_id TEXT,source_parts TEXT);
                INSERT INTO equipment_annotations VALUES($asset,'Check the seams','Compare in game'),('family:original','Family note','');
                INSERT INTO equipment_baseline VALUES('original',$parts);
                """;
            setup.Parameters.AddWithValue("$asset", "asset:" + EquipmentAssetPlanning.GenderId(pieceOne, "m"));
            setup.Parameters.AddWithValue("$parts", JsonSerializer.Serialize(new { nu_m = new { parts = new[] { new { cdf = relative + pieceOne } } } }));
            setup.ExecuteNonQuery();
        }
        var catalogue = new LiveWearableCatalogue(root, root, appDatabase: appDb);
        using var sessions = new BlenderSessionPool();
        var window = new ArmourAssetWindow(catalogue, new Router(), 1, sessions);
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/MistApp;component/Themes/DarkTheme.xaml", UriKind.Relative) });
        Show(window, () =>
        {
            Button? FindPiece(string file) => Find<Button>(window, b => b.ToolTip is TextBlock t && t.Text.Contains(file));
            PumpUntil(() => FindPiece(pieceOne)?.ToolTip is TextBlock tip && tip.Text.Contains("CHR + diffuse owner")
                && FindPiece(pieceTwo)?.ToolTip is TextBlock other && other.Text.Contains("Diffuse owner only"));
            var owner = FindPiece(pieceOne)!;
            var tooltip = Assert.IsType<TextBlock>(owner.ToolTip).Text;
            Assert.Contains("Missing races: Harani", tooltip);
            Assert.Contains("CHR: ar_plate01.chr", tooltip);
            Assert.Contains("Diffuse: ar_plate01_df.dds", tooltip);
            Assert.Contains("Note: Check the seams", tooltip);
            Assert.Contains("Action: Compare in game", tooltip);
            Assert.NotNull(Find<Ellipse>(owner, dot => AutomationProperties.GetName(dot) == "CHR + diffuse owner"));
            Assert.NotNull(Find<Ellipse>(owner, dot => AutomationProperties.GetName(dot) == "Note"));
            Assert.NotNull(Find<Ellipse>(owner, dot => AutomationProperties.GetName(dot) == "Action"));
            Assert.NotNull(Find<Ellipse>(FindPiece(pieceTwo)!, dot => AutomationProperties.GetName(dot) == "Diffuse owner only"));
            Assert.NotNull(Find<Border>(window, b => ReferenceEquals(b.BorderBrush, window.FindResource("Theme.Error")) && Find<Button>(b, candidate => candidate == owner) is not null));
            Assert.NotNull(Find<StackPanel>(window, panel => panel.ToolTip is TextBlock text && text.Text.Contains("Family note")));
            var setLabel = Find<TextBlock>(window, text => text.Text == "plate01");
            Assert.NotNull(setLabel);
            Assert.Null(Assert.IsType<DockPanel>(Assert.IsType<StackPanel>(setLabel!.Parent).Parent).ToolTip);

            // A child Image can raise this event while its parent Grid is measuring.
            var tile = Assert.IsType<Grid>(owner.Content);
            var child = new Image();
            tile.Children.Add(child);
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            var rebuilds = 0;
            window.RowsChanged += () => rebuilds++;
            RaiseDpiChanged(child);
            Assert.Equal(0, rebuilds);
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Assert.Equal(0, rebuilds);
            RaiseDpiChanged(window);
            RaiseDpiChanged(window);
            Assert.Equal(0, rebuilds);
            PumpUntil(() => rebuilds == 1);
        });
    });

    private static void RaiseDpiChanged(UIElement source)
    {
        var args = (DpiChangedEventArgs)Activator.CreateInstance(typeof(DpiChangedEventArgs),
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null,
            args: [new DpiScale(1, 1), new DpiScale(1.5, 1.5), Window.DpiChangedEvent, source], culture: null)!;
        source.RaiseEvent(args);
    }

    [Fact]
    public void NativeUvOverlayUsesTextureCoordinates() => OnSta(_ =>
    {
        using var edges = JsonDocument.Parse("[[[0.25,0.8],[0.75,0.2]]]");
        var geometry = ArmourAssetWindow.UvGeometry(edges.RootElement, 200, 100);
        Assert.InRange(geometry.Bounds.X, 49.99, 50.01);
        Assert.InRange(geometry.Bounds.Y, 19.99, 20.01);
        Assert.InRange(geometry.Bounds.Width, 99.99, 100.01);
        Assert.InRange(geometry.Bounds.Height, 59.99, 60.01);
    });
}
