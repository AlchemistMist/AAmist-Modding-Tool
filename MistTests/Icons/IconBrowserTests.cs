// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistModules.Contracts;
using MistModules.Icons.Layout;
using MistModules.Icons.Services;
using MistUi;
using static MistTests.AssetGalleryScrollTests;

namespace MistTests.Icons;

public sealed class IconBrowserTests
{
    [Fact]
    public void ResultExtentIncludesAllIconsAndLastIconCanBePreviewedAfterOneJump() => OnSta(root =>
    {
        var path = Path.Combine(root, "game.sqlite3");
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString))
        {
            c.Open(); using var create = c.CreateCommand();
            create.CommandText = """
                CREATE TABLE icons(id INTEGER PRIMARY KEY,filename TEXT);
                WITH RECURSIVE ids(id) AS (VALUES(1) UNION ALL SELECT id+1 FROM ids WHERE id<1200)
                INSERT INTO icons SELECT id,'icon_' || id || '.dds' FROM ids;
                """;
            create.ExecuteNonQuery();
        }
        var assets = Directory.CreateDirectory(Path.Combine(root, "ui", "icon"));
        File.WriteAllBytes(Path.Combine(assets.FullName, "icon_1200.dds"), MistTests.Data.DdsTests.MakeDds());
        File.WriteAllBytes(Path.Combine(assets.FullName, "_bad.dds"), MistTests.Data.DdsTests.MakeDds());
        using var db = new GameDatabase(path);
        db.Open();
        var service = new IconService(db, new IconLoader(root));
        Assert.Equal("icon_1200.dds", service.FindIcon(1200)?.Filename);
        Assert.Equal(1200, Assert.Single(service.Search("1200", 1, 100).Rows).Id);
        Assert.Empty(service.Search("%", 1, 100).Rows);
        Assert.Null(service.LoadById(1));
        Assert.NotNull(service.LoadForDisplay("icon_1.dds"));
        var view = new IconsView(service);
        Show(new Window { Content = view, Width = 850, Height = 620 }, () =>
        {
            var list = (DataGrid)view.FindName("Results");
            PumpUntil(() => list.Items.Count == 1200);
            var scroll = Find<ScrollViewer>(list)!;
            PumpUntil(() => scroll.ExtentHeight == 1200);
            var last = Assert.IsType<VirtualSearchResults<IconRecord>.Slot>(list.Items[1199]);
            Assert.Null(last.Row);
            scroll.ScrollToEnd();
            PumpUntil(() => last.Row?.Id == 1200);
            Assert.Equal(1200, scroll.ExtentHeight);
            Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset);
            Assert.Null(Assert.IsType<VirtualSearchResults<IconRecord>.Slot>(list.Items[500]).Row);
            list.SelectedIndex = last.Index;
            var preview = (Image)view.FindName("Preview");
            PumpUntil(() => preview.Source is BitmapSource { PixelWidth: 8, PixelHeight: 8 });
        });
    });
}
