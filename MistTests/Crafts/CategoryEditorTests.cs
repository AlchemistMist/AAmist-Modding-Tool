// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Crafts.Layout;
using MistModules.Crafts.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MistTests.Crafts;
public sealed class CategoryEditorTests : IDisposable
{
    private readonly string _path=Path.Combine(Path.GetTempPath(),"MistCategoryEditor_"+Guid.NewGuid()+".sqlite3");
    private readonly GameDatabase _db;
    private readonly CraftService _service;
    public CategoryEditorTests(){WorkbenchTests.CreateDatabase(_path);_db=new(_path);_db.Open();_service=new(_db);}
    [Fact]
    public void FolioModeEmbedsEditorAndRestoresPendingChanges()
    {
        Exception? failure=null;var thread=new Thread(()=>
        {
            Window? host=null;
            try
            {
                var folio=new FolioView(_service,_=>null);
                host=new Window { Content=folio,Width=1480,Height=760,ShowInTaskbar=false,ShowActivated=false,Left=-10000,Top=-10000,WindowStartupLocation=WindowStartupLocation.Manual };
                host.Show();host.UpdateLayout();
                var root=Descendants(folio).OfType<ListView>().Single(l=>l.Name=="CategoryAResults");
                Assert.NotEmpty(root.Items.Cast<CategoryEditorRow>());
                root.SelectedIndex=0;var selected=(CategoryEditorRow)root.SelectedItem;
                Descendants(folio).OfType<TextBox>().Single(t=>t.Name=="NewCategoryAName").Text="Folio rename";
                void Click(string text)=>Descendants(folio).OfType<Button>().Single(b=>b.Content as string==text).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Click("Rename");Click("Move down");
                var state=folio.CaptureState();
                var restored=new FolioView(_service,_=>null);restored.RestoreState(state);
                host.Content=restored;folio=restored;host.UpdateLayout();
                Assert.Contains(Descendants(folio).OfType<ListView>().Single(l=>l.Name=="CategoryAResults").Items.Cast<CategoryEditorRow>(),r=>r.Name=="Folio rename");
                Click("Apply");
                Assert.Contains(_service.GetRecipeCategoryEditorCatalog().Nodes,n=>n.Level==0&&n.Id==selected.Id&&n.Name=="Folio rename");
            }
            catch(Exception ex){failure=ex;}
            finally{host?.Close();}
        });thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(45)));if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    [Fact]
    public void FolioRenamesReordersAndRejectsUsedCategoryRemoval()
    {
        var original=_service.GetRecipeCategoryEditorCatalog().Nodes;
        var root=original.First(n=>n.Level==0);
        var draft=original.Select(n=>n==root?n with { Name="Renamed root",Order=99 }:n).ToList();
        _service.ApplyRecipeCategories(null,new(),new(),[],original,draft);
        var saved=_service.GetRecipeCategoryEditorCatalog().Nodes;
        Assert.Contains(saved,n=>n.Level==0&&n.Id==root.Id&&n.Name=="Renamed root"&&n.Order==99);
        Assert.Throws<InvalidOperationException>(()=>_service.ApplyRecipeCategories(null,new(),new(),[],original,draft));
        var used=saved.First(n=>n.Level==3&&n.Id==31);
        Assert.Throws<InvalidOperationException>(()=>_service.ApplyRecipeCategories(null,new(),new(),[],saved,saved.Where(n=>n!=used).ToList()));
        var addition=_service.ApplyRecipeCategories(null,new(),new(),[new(0,-1,null,"Empty",100,true)]);
        var beforeDelete=_service.GetRecipeCategoryEditorCatalog().Nodes;
        _service.ApplyRecipeCategories(null,new(),new(),[],beforeDelete,beforeDelete.Where(n=>!(n.Level==0&&n.Id==addition.NewIds[-1])).ToList());
        Assert.DoesNotContain(_service.GetRecipeCategoryEditorCatalog().Nodes,n=>n.Level==0&&n.Id==addition.NewIds[-1]);
    }
    [Fact]
    public void SaveCreatesHierarchyAndOnlyChangesRecipeCategoryFields()
    {
        var before=_service.Load(10);var original=_service.GetRecipeCategoryAssignment(10);
        var nodes=new[]{new RecipeCategoryNode(0,-1,null,"New A",9,true),new RecipeCategoryNode(1,-2,-1,"New B",9,true),new RecipeCategoryNode(2,-3,-2,"New C",9,true),new RecipeCategoryNode(3,-4,-3,"New D",9,true)};
        var result=_service.ApplyRecipeCategories(10,original,new(-3,-4),nodes);
        Assert.Equal(4,result.NewIds.Count);Assert.Equal(new RecipeCategoryAssignment(result.NewIds[-3],result.NewIds[-4]),_service.GetRecipeCategoryAssignment(10));
        var after=_service.Load(10);var expected=before with { Records=before.Records.Select(r=>r.Table!="crafts"?r:r with { Values=new(r.Values) { ["craft_c_category_id"]=result.Assignment.C,["craft_d_category_id"]=result.Assignment.D } }).ToList() };
        Assert.True(CraftService.SameSnapshot(expected,after));
        var catalog=_service.GetRecipeCategoryEditorCatalog();var node=catalog.Nodes.Single(n=>n.Level==3&&n.Id==result.Assignment.D);
        Assert.Equal(new[]{"New A","New B","New C","New D"},catalog.Family(node).Select(n=>n.Name));
        Assert.Throws<InvalidOperationException>(()=>_service.ApplyRecipeCategories(10,original,new(),[]));
    }
    [Fact]
    public void AddingCategoryKeepsAnExistingDOnlyAssignmentValid()
    {
        var original=_service.GetRecipeCategoryAssignment(10);Assert.Null(original.C);Assert.Equal(31,original.D);
        var result=_service.ApplyRecipeCategories(10,original,original,[new(0,-1,null,"New root",9,true)]);
        Assert.Equal(original,result.Assignment);Assert.Equal(original,_service.GetRecipeCategoryAssignment(10));
    }
    [Fact]
    public void InvalidAssignmentRollsBackNewCategoriesAndAssignment()
    {
        var before=_service.GetRecipeCategoryEditorCatalog();var original=_service.GetRecipeCategoryAssignment(10);
        Assert.Throws<ArgumentException>(()=>_service.ApplyRecipeCategories(10,original,new(21,32),[new(0,-1,null,"Must roll back",9,true)]));
        Assert.Equal(before.Nodes.Count,_service.GetRecipeCategoryEditorCatalog().Nodes.Count);Assert.Equal(original,_service.GetRecipeCategoryAssignment(10));
    }
    [Fact]
    public void CategoryBrowseHighlightsFamilyWithoutHidingSiblingsAndSavesNewChild()
    {
        Exception? failure=null;var thread=new Thread(()=>
        {
            CategoryEditorWindow? window=null;
            try
            {
                if(Environment.GetEnvironmentVariable("MIST_CATEGORY_RENDER")=="1")
                {
                    var app=Application.Current??new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.Controls.xaml",UriKind.Relative) });
                }
                window=new(_service,_=>null,10,1,_service.GetRecipeCategoryAssignment(10),_=>{});
                window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MistApp;component/Themes/DarkTheme.xaml",UriKind.Relative) });
                window.Background=(Brush)window.FindResource("Theme.Background");window.Foreground=(Brush)window.FindResource("Theme.Text");window.ShowInTaskbar=false;window.ShowActivated=false;window.Left=-10000;window.Top=-10000;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Show();window.UpdateLayout();
                ListView List(char level)=>Descendants(window).OfType<ListView>().Single(l=>l.Name==$"Category{level}Results");
                ListView Crafts()=>Descendants(window).OfType<ListView>().Single(l=>l.Name=="CategoryCraftResults");
                void Click(string label){Descendants(window).OfType<Button>().Single(b=>b.Content as string==label).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));window.UpdateLayout();}
                List('A').SelectedItem=List('A').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==2);window.UpdateLayout();
                Assert.Equal(2,List('C').Items.Count);Assert.True(List('C').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==22).Related);Assert.False(List('C').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==21).Related);
                Assert.Single(Crafts().Items);Click("All");Assert.Equal(2,Crafts().Items.Count);
                List('C').SelectedItem=List('C').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==21);window.UpdateLayout();
                Assert.True(List('A').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==1).Related);Assert.True(List('D').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==31).Related);
                Descendants(window).OfType<TextBox>().Single(t=>t.Name=="NewCategoryDName").Text="New child";Click("+ D");
                Assert.Contains(List('D').Items.Cast<CategoryEditorRow>(),r=>r.Node.IsNew);Click("Use category");Click("Apply");
                var assignment=_service.GetRecipeCategoryAssignment(10);Assert.Equal(21,assignment.C);Assert.Equal(33,assignment.D);
                Assert.Single(Crafts().Items);
                List('C').SelectedItem=List('C').Items.Cast<CategoryEditorRow>().Single(r=>r.Id==22);Click("Use category");Click("Revert");Assert.Equal(assignment,_service.GetRecipeCategoryAssignment(10));
                if(Environment.GetEnvironmentVariable("MIST_CATEGORY_RENDER")=="1")
                {
                    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
                    var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(MistTests.Helpers.ProjectTestHelper.RepoRoot,"artifacts","category-editor-review.png"));encoder.Save(output);
                }
            }
            catch(Exception ex){failure=ex;}
            finally { if(failure is null)window?.Close(); }
        });thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(45)));if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);yield return child;foreach(var descendant in Descendants(child))yield return descendant;}
    }
    public void Dispose(){_db.Dispose();SqliteConnection.ClearAllPools();File.Delete(_path);}
}
