// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Crafts.Layout;
using MistModules.Crafts.Services;

namespace MistTests.Crafts;

public sealed class WorkbenchEditorTests : IDisposable
{
    private readonly string _path=Path.Combine(Path.GetTempPath(),"MistWorkbenchEditor_"+Guid.NewGuid()+".sqlite3");
    private readonly GameDatabase _db;
    private readonly CraftService _service;
    public WorkbenchEditorTests()
    {
        WorkbenchTests.CreateDatabase(_path);_db=new(_path);_db.Open();_service=new(_db);
        Sql("INSERT INTO doodad_funcs VALUES(100,12,'DoodadFuncCraftPack',99)");
    }
    private void Sql(string sql) { using var c=_db.OpenConnection(false);using var q=c.CreateCommand();q.CommandText=sql;q.ExecuteNonQuery(); }
    [Fact]
    public void MembershipApplyOnlyChangesThisCraftAndSupportsRemovalAndConcurrency()
    {
        var before=_service.Load(10);var baseline=_service.GetCraftPackIds(10);
        _service.ApplyWorkbenchMembership(10,baseline,new HashSet<long>{999});
        Assert.Equal(new long[]{999},_service.GetCraftPackIds(10));
        Assert.True(CraftService.SameSnapshot(before,_service.Load(10)));
        Assert.Contains(70,_service.GetCraftPackIds(20));
        Assert.Throws<InvalidOperationException>(()=>_service.ApplyWorkbenchMembership(10,baseline,new HashSet<long>{70,999}));
        Assert.Equal(new long[]{999},_service.GetCraftPackIds(10));
        Assert.Throws<InvalidOperationException>(()=>_service.ApplyWorkbenchMembership(10,new HashSet<long>{999},new HashSet<long>{70,123456}));
        Assert.Equal(new long[]{999},_service.GetCraftPackIds(10));
    }
    [Fact]
    public void CatalogDerivesProfessionFromRecipeSkillAndDoesNotCapPackCrafts()
    {
        Sql("INSERT INTO craft_pack_crafts SELECT 10000+id,70,id FROM crafts WHERE id>=1000");
        var catalog=_service.GetWorkbenchCatalog();
        Assert.Contains(new WorkbenchPackProfession(70,7),catalog.PackProfessions);
        Assert.Contains(new WorkbenchPackProfession(70,8),catalog.PackProfessions);
        Assert.Contains(70,catalog.MatchingPacks(new HashSet<long>{7},false));
        Assert.DoesNotContain(999,catalog.MatchingPacks(new HashSet<long>{7},false));
        Assert.Contains(999,catalog.MatchingPacks(new HashSet<long>(),true));
        Assert.Empty(catalog.MatchingPacks(new HashSet<long>(),false));
        Assert.Equal(1007,_service.GetWorkbenchPackCrafts(70).Count);
        Assert.Equal(7,_service.GetSkillProfession(1));
    }
    [Fact]
    public void UsageColumnsCountDistinctCraftsPacksAndBenchesAcrossSharedLinks()
    {
        // Bench 2 uses both packs. Repeated recipe and function rows must not inflate counts.
        Sql("INSERT INTO craft_pack_crafts VALUES(50,999,10),(51,999,30); INSERT INTO doodad_funcs VALUES(101,12,'DoodadFuncCraftPack',99)");
        var catalog=_service.GetWorkbenchCatalog();
        var pack=catalog.Packs.Single(p=>p.Id==70);Assert.Equal(2,pack.CraftCount);Assert.Equal(2,pack.BenchCount);
        pack=catalog.Packs.Single(p=>p.Id==999);Assert.Equal(2,pack.CraftCount);Assert.Equal(2,pack.BenchCount);
        var bench=catalog.Benches.Single(b=>b.Id==2);Assert.Equal(3,bench.CraftCount);Assert.Equal(2,bench.PackCount);
        Assert.Equal(new WorkbenchUsage(2,3),catalog.CraftUsage[10]);
        var craft=_service.GetWorkbenchPackCrafts(70,catalog.CraftUsage).Single(c=>c.Id==10);
        Assert.Equal(2,craft.PackCount);Assert.Equal(3,craft.BenchCount);Assert.Equal("Iron Sword",craft.ProductName);
    }
    [Fact]
    public void WorkbenchEditorUsesIndependentListsAndSavesOnlyMembership()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            WorkbenchEditorWindow? window=null;
            try
            {
                if(Environment.GetEnvironmentVariable("MIST_WORKBENCH_RENDER")=="1")
                {
                    var app=Application.Current??new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml",UriKind.Relative) });
                }
                var original=_service.Load(30);
                window=new(_service,_=>null,30,1,100,"Test item",null,[],()=>{});
                window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                window.Background=(Brush)window.FindResource("Theme.Background");window.Foreground=(Brush)window.FindResource("Theme.Text");
                window.ShowInTaskbar=false;window.ShowActivated=false;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-10000;window.Top=-10000;window.Show();
                void Layout(){window.Measure(new Size(1280,820));window.Arrange(new Rect(0,0,1280,820));window.UpdateLayout();}
                Layout();
                ListBox List(string name)=>Descendants(window).OfType<ListBox>().Single(l=>l.Name==name);
                void Click(string text)=>Descendants(window).OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var packs=List("PackBrowse");var benches=List("WorkbenchBrowse");
                string Count(string name)=>Descendants(window).OfType<TextBlock>().Single(t=>t.Name==name).Text;
                Assert.Equal("2 of 3",Count("WorkbenchResultCount"));Assert.Equal("1 of 2",Count("PackResultCount"));Assert.Equal("0",Count("CraftResultCount"));
                Assert.Single(packs.Items);Assert.Equal(2,benches.Items.Count);
                Assert.Equal(new[]{"ID","Name","Crafts","Benches"},((GridView)((ListView)packs).View).Columns.Select(c=>c.Header));
                Assert.Equal(new[]{"ID","Name","Crafts","Packs"},((GridView)((ListView)benches).View).Columns.Select(c=>c.Header));
                Assert.Equal(new[]{"ID","Icon","Name","Packs","Benches"},((GridView)((ListView)List("PackCrafts")).View).Columns.Select(c=>c.Header));
                packs.SelectedItem=packs.Items.Cast<CraftPickerRow>().Single(p=>p.Id==70);Layout();
                Assert.Equal(2,List("PackWorkbenches").Items.Count);Assert.Equal(2,List("PackCrafts").Items.Count);
                Assert.Equal("2",Count("CraftResultCount"));
                Assert.True(WorkbenchEditorWindow.GetRelatedIds(benches)!.SetEquals(new long[]{1,2}));
                var relatedBench=(ListViewItem)benches.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.Same(window.FindResource("Theme.Success"),relatedBench.Foreground);
                Assert.Equal(2,benches.Items.Count); // Pack selection does not filter the main workbench browser.
                List("PackCrafts").SelectedIndex=0;Layout();
                Assert.Contains(Descendants(window).OfType<TextBlock>(),t=>t.Text=="Materials for craft #10");
                List("PackWorkbenches").SelectedIndex=0;Layout();
                Assert.Null(benches.SelectedItem);Assert.Single(List("WorkbenchPacks").Items);
                Assert.True(WorkbenchEditorWindow.GetRelatedIds(packs)!.SetEquals(new long[]{70}));
                Assert.Same(window.FindResource("Theme.Success"),((ListViewItem)packs.ItemContainerGenerator.ContainerFromIndex(0)).Foreground);
                List("WorkbenchPacks").SelectedIndex=0;Assert.Null(packs.SelectedItem);
                Click("Add craft to selected pack");Layout();Assert.Single(List("AssignedPacks").Items);
                Assert.Empty(_service.GetCraftPackIds(30)); // Draft membership only.
                Click("Apply");Assert.Contains(70,_service.GetCraftPackIds(30));
                Assert.True(CraftService.SameSnapshot(original,_service.Load(30)));
                Layout();List("AssignedPacks").SelectedIndex=0;Layout();Assert.Null(packs.SelectedItem);Assert.Null(List("WorkbenchPacks").SelectedItem);
                Assert.Equal(3,List("PackCrafts").Items.Count);
                var remove=Descendants(List("AssignedPacks")).OfType<Button>().Single(b=>b.Content as string=="x");remove.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Click("Revert");Assert.Contains(70,_service.GetCraftPackIds(30));Assert.Single(List("AssignedPacks").Items);
                Click("None");Assert.Empty(packs.Items);Assert.Empty(benches.Items);
                Assert.Equal("0 of 3",Count("WorkbenchResultCount"));Assert.Equal("0 of 2",Count("PackResultCount"));
                Click("All");Assert.Equal(2,packs.Items.Count);Assert.Contains(benches.Items.Cast<WorkbenchEditorWindow.ProfessionBench>(),b=>b.Profession=="No recipes");
                Assert.Equal("3 of 3",Count("WorkbenchResultCount"));Assert.Equal("2 of 2",Count("PackResultCount"));
                Assert.DoesNotContain(Descendants(packs),e=>e is CheckBox);
                Layout();
                var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1280,820,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
                var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                var imagePath=Path.Combine(MistTests.Helpers.ProjectTestHelper.RepoRoot,"artifacts","workbench-editor-review.png");using var output=File.Create(imagePath);encoder.Save(output);
            }
            catch(Exception ex){error=ex;}
            finally{if(error is null)window?.Close();System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();}
        });thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(45)));if(error is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {var child=VisualTreeHelper.GetChild(root,i);yield return child;foreach(var descendant in Descendants(child))yield return descendant;}
    }
    public void Dispose(){_db.Dispose();SqliteConnection.ClearAllPools();File.Delete(_path);}
}
