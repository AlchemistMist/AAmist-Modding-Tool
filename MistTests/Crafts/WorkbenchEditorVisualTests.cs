// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistModules.Crafts.Layout;
using MistModules.Crafts.Services;
using MistTests.Helpers;
using MistUi.MapViewport;

namespace MistTests.Crafts;

public sealed class WorkbenchEditorVisualTests
{
    [SkippableFact]
    public void RealGameWorkbenchEditorRendersProfessionAndRecipeIconsOnSnapshot()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("MIST_WORKBENCH_RENDER")=="1","Opt-in real-game visual review.");
        var root=ProjectTestHelper.RepoRoot;var source=Path.Combine(root,"MistBin","Mist_game_data","db","mist_compact.sqlite3");
        Skip.IfNot(File.Exists(source),"Game database absent.");
        var path=Path.Combine(Path.GetTempPath(),"MistWorkbenchVisual_"+Guid.NewGuid()+".sqlite3");
        using(var from=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=source,Mode=SqliteOpenMode.ReadOnly }.ToString()))
        using(var to=new SqliteConnection($"Data Source={path}")){from.Open();to.Open();from.BackupDatabase(to);}
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            WorkbenchEditorWindow? window=null;
            try
            {
                var app=Application.Current??new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml",UriKind.Relative) });
                using var db=new GameDatabase(path);db.Open();var service=new CraftService(db);
                var loader=new IconLoader(Path.Combine(root,"game"));
                BitmapSource? Icon(string? file)=>loader.Load(file) is { } image?DdsBitmap.Create(image):null;
                var product=service.GetOverviewItem(65315);
                window=new(service,Icon,12540,61504,product.Id,product.Name,product.IconFilename,[],()=>{});
                window.Background=(Brush)app.FindResource("Theme.Background");window.Foreground=(Brush)app.FindResource("Theme.Text");
                window.ShowInTaskbar=false;window.ShowActivated=false;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-10000;window.Top=-10000;window.Show();window.UpdateLayout();
                ListBox List(string name)=>Descendants(window).OfType<ListBox>().Single(l=>l.Name==name);
                Assert.True(List("PackBrowse").Items.Count>5);var pack=List("PackBrowse").Items.Cast<CraftPickerRow>().First(p=>p.Id==30);List("PackBrowse").SelectedItem=pack;window.UpdateLayout();
                Assert.NotEmpty(List("PackWorkbenches").Items);Assert.NotEmpty(List("PackCrafts").Items);List("PackWorkbenches").SelectedIndex=0;List("PackCrafts").SelectedIndex=0;window.UpdateLayout();
                Assert.Contains(Descendants(List("PackCrafts")).OfType<Image>(),i=>i.Source is not null);
                var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(root,"artifacts","workbench-editor-real-review.png"));encoder.Save(output);
                Assert.NotEmpty(service.GetWorkbenchCatalog().Packs);
            }
            catch(Exception ex){failure=ex;}
            finally { window?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(60)));SqliteConnection.ClearAllPools();File.Delete(path);
        if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    [SkippableFact]
    public void RecipeInfoDividerResizesHeaderAndBodyAndKeepsWorkbenchListBounded()
    {
        var root=ProjectTestHelper.RepoRoot;var source=Path.Combine(root,"MistBin","Mist_game_data","db","mist_compact.sqlite3");
        Skip.IfNot(File.Exists(source),"Game database absent.");
        var folder=Path.Combine(Path.GetTempPath(),"MistRecipeInfo_"+Guid.NewGuid());Directory.CreateDirectory(folder);var path=Path.Combine(folder,"game.sqlite3");
        using(var from=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=source,Mode=SqliteOpenMode.ReadOnly }.ToString()))
        using(var to=new SqliteConnection($"Data Source={path}")){from.Open();to.Open();from.BackupDatabase(to);}
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            Window? window=null;
            try
            {
                var rendering=Environment.GetEnvironmentVariable("MIST_RECIPE_INFO_RENDER")=="1";
                if(rendering)
                {
                    var app=Application.Current??new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml",UriKind.Relative) });
                }
                using var db=new GameDatabase(path);db.Open();var service=new CraftService(db);
                var loader=new IconLoader(Path.Combine(root,"game"));BitmapSource? Icon(string? file)=>loader.Load(file) is { } image?DdsBitmap.Create(image):null;
                var membership=service.GetCraftPackIds(12540);service.ApplyWorkbenchMembership(12540,membership,membership.Append(16L).ToHashSet()); // Snapshot only: exercise more than five benches.
                var store=new EquipmentCraftSetStore(Path.Combine(folder,"sets.sqlite3"));var set=store.Create("Recipe layout review");store.AddItem(set.Id,65315);
                var board=new EquipmentSetEditor(set,store,service,Icon,(_,_)=>{});
                board.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                window=new Window { Content=board,Width=1280,Height=650,ShowInTaskbar=false,ShowActivated=false,Left=-10000,Top=-10000 };
                window.Background=(Brush)board.FindResource("Theme.Background");window.Foreground=(Brush)board.FindResource("Theme.Text");window.Show();window.UpdateLayout();
                var splitter=Descendants(board).OfType<GridSplitter>().First(s=>s.Name=="RecipeInfoSplitter");var body=(Grid)splitter.Parent;
                var header=Descendants(body).OfType<FrameworkElement>().First(e=>e.Name=="RecipeItemHeader");var tabs=Descendants(body).OfType<FrameworkElement>().First(e=>e.Name=="RecipeTabHeader");
                var beforeWidth=header.ActualWidth;var beforeTabs=tabs.ActualWidth;var beforeHeight=header.ActualHeight;
                splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0,0) { RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragStartedEvent });
                splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(80,0) { RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
                splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(80,0,false) { RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });window.UpdateLayout();
                Assert.Equal(beforeWidth+80,header.ActualWidth,1);Assert.Equal(beforeTabs-80,tabs.ActualWidth,1);Assert.Equal(beforeHeight,header.ActualHeight,1);
                Assert.Equal(48,body.RowDefinitions[0].ActualHeight,1);Assert.Equal(280,board.Capture().InfoWidths![65315],1);
                var list=Descendants(board).OfType<DataGrid>().First(g=>g.Name=="RecipeWorkbenchList");
                Assert.Equal(136,list.MaxHeight);Assert.True(list.ActualHeight<=136);Assert.True(list.Items.Count>5);Assert.True(list.Columns[1].ActualWidth>100);Assert.Equal(new[]{"ID","Name"},list.Columns.Select(c=>c.Header));
                var actions=Descendants(board).OfType<WrapPanel>().First(p=>p.Name=="RecipeActionBar");
                Assert.Equal(HorizontalAlignment.Left,actions.HorizontalAlignment);Assert.Equal(28,actions.Height);
                var delete=actions.Children.OfType<Button>().Single(b=>b.Content as string=="Delete recipe");Assert.Same(board.FindResource("Theme.Error"),delete.Foreground);
                var table=Descendants(board).OfType<Grid>().First(g=>g.Name=="RecipeMaterials");Assert.True(table.RowDefinitions[1].ActualHeight<28);
                window.Width=1000;window.UpdateLayout();Assert.True(table.ColumnDefinitions.Sum(c=>c.ActualWidth)<=table.ActualWidth+1);
                splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0,0) { RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragStartedEvent });
                splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(500,0) { RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
                splitter.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(500,0,false) { RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });window.UpdateLayout();
                Assert.All(actions.Children.OfType<Button>(),b=>Assert.True(b.TranslatePoint(new Point(),actions).Y+b.ActualHeight<=actions.ActualHeight+1));
                window.Height=350;window.UpdateLayout();
                var container=Descendants(board).OfType<ScrollViewer>().Single(s=>s.Content is System.Windows.Controls.Primitives.UniformGrid);container.ScrollToTop();window.UpdateLayout();Assert.True(container.ScrollableHeight>0);
                var wheel=new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,-120) { RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent };
                header.RaiseEvent(wheel);window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);window.UpdateLayout();Assert.True(container.VerticalOffset>0);
                window.Width=1280;window.Height=650;container.ScrollToTop();window.UpdateLayout();
                Assert.Equal(new[]{"Edit category","Edit workbenches","Edit skill","Apply","Revert","Delete recipe"},actions.Children.OfType<Button>().Select(b=>b.Content));
                var restored=new EquipmentSetEditor(set,store,service,Icon,(_,_)=>{},board.Capture());Assert.Equal(board.Capture().InfoWidths![65315],restored.Capture().InfoWidths![65315],1);
                if(rendering)
                {
                    var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(root,"artifacts","recipe-info-layout-review.png"));encoder.Save(output);
                }
            }
            catch(Exception ex){failure=ex;}
            finally{window?.Close();}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(60)));SqliteConnection.ClearAllPools();Directory.Delete(folder,true);
        if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    [SkippableFact]
    public void RealCategoryEditorRendersHierarchyAndCraftPreviewOnSnapshot()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("MIST_CATEGORY_REAL_RENDER")=="1","Opt-in category visual review.");
        var root=ProjectTestHelper.RepoRoot;var source=Path.Combine(root,"MistBin","Mist_game_data","db","mist_compact.sqlite3");Skip.IfNot(File.Exists(source),"Game database absent.");
        var path=Path.Combine(Path.GetTempPath(),"MistCategoryVisual_"+Guid.NewGuid()+".sqlite3");
        using(var from=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=source,Mode=SqliteOpenMode.ReadOnly }.ToString()))
        using(var to=new SqliteConnection($"Data Source={path}")){from.Open();to.Open();from.BackupDatabase(to);}
        Exception? failure=null;var thread=new Thread(()=>
        {
            CategoryEditorWindow? window=null;
            try
            {
                var app=Application.Current??new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml",UriKind.Relative) });
                using var db=new GameDatabase(path);db.Open();var service=new CraftService(db);var loader=new IconLoader(Path.Combine(root,"game"));BitmapSource? Icon(string? file)=>loader.Load(file) is { } image?DdsBitmap.Create(image):null;
                window=new(service,Icon,12540,61504,service.GetRecipeCategoryAssignment(12540),_=>{});window.Background=(Brush)app.FindResource("Theme.Background");window.Foreground=(Brush)app.FindResource("Theme.Text");window.ShowInTaskbar=false;window.ShowActivated=false;window.Left=-10000;window.Top=-10000;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Show();window.UpdateLayout();
                var categories=Descendants(window).OfType<ListView>().Single(l=>l.Name=="CategoryCResults");categories.SelectedIndex=0;window.UpdateLayout();
                var crafts=Descendants(window).OfType<ListView>().Single(l=>l.Name=="CategoryCraftResults");Assert.NotEmpty(crafts.Items);
                var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(root,"artifacts","category-editor-real-review.png"));encoder.Save(output);
            }
            catch(Exception ex){failure=ex;}
            finally{window?.Close();}
        });thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(60)));SqliteConnection.ClearAllPools();File.Delete(path);if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);yield return child;foreach(var descendant in Descendants(child))yield return descendant;}
    }
}
