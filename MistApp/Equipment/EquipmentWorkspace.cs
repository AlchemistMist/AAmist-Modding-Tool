// Author: AAmistAI
using System.IO;
using MistCore.Blender;
using MistCore.Review;
using MistUi.Blender;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MistCore.Db.Game;
using MistModules.Contracts;

namespace MistApp.Equipment;
public sealed partial class EquipmentWorkspace : UserControl, IDataWindowSessionContent
{
    private readonly GameDatabase gameDb;
    private readonly Router router;
    private readonly List<SetPreviewWindow> setPreviews=[];
    private int nextPreview;
    private readonly List<TextureReviewWindow> textureReviews=[];
    private readonly ComboBox workerCount=new(){Width=55,Margin=new Thickness(4,0,8,0),ItemsSource=new[]{1,2,4,6,8},SelectedItem=Environment.ProcessorCount>=16?4:Environment.ProcessorCount>=8?2:1};
    private readonly ProgressBar progressBar=new(){Width=180,Height=14,Minimum=0,Maximum=1,Margin=new Thickness(8,0,8,0)};
    private readonly TextBlock processingCount=new(){VerticalAlignment=VerticalAlignment.Center};
    private EquipmentStore? store;
    private BlenderSessionPool? blenderSessions;
    private string? blenderExecutable;
    private Task? blenderStartup;
    private bool closing;

    private EquipmentHost? host;
    private EquipmentWindow? viewer, sheet;
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(12)};
    private BlenderRenderJob? renderer;
    private bool generating;
    private Window? mainWindow;
    public bool IsBusy=>applyingAssets||store?.IsSessionBusy==true||generating||setPreviews.Any(w=>w.IsRendering);
    public EquipmentWorkspace(GameDatabase gameDb,Router router)
    {
        this.gameDb=gameDb;this.router=router;
        assetApply.Progress+=message=>Dispatcher.BeginInvoke(new Action(()=>{if(applyingAssets&&reportingAssetProgress)status.Text=message;}));
        var root=new DockPanel();var bar=new WrapPanel{Margin=new Thickness(8)};DockPanel.SetDock(bar,Dock.Top);
        Add("Asset viewer",()=>Open(false));Add("Equipment sheet",()=>Open(true));Add("Texture review",OpenTextures);Add("Apply to game assets",ApplyGameAssets);Add("Recover interrupted Apply",RecoverGameAssets);Add("Refresh compact baseline",Refresh);Add("Generate thumbnails now",()=>Generate(false));Add("Generate pieces",()=>Generate(true));Add("Cancel generation",()=>renderer?.Cancel());
        void Add(string label,Action action){var b=new Button{Content=label,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,0,6,0)};b.Click+=(_,_)=>action();bar.Children.Add(b);}
        bar.Children.Add(new TextBlock{Text="Blender workers",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)});
        bar.Children.Add(workerCount);
        root.Children.Add(bar);status.Text="Equipment baseline and edits are stored in app.sqlite3. Open the viewer or sheet to begin. Game source: "+BootPaths.GameAssetsDir;var footer=new StatusBar();DockPanel.SetDock(footer,Dock.Bottom);footer.Items.Add(progressBar);footer.Items.Add(processingCount);root.Children.Add(footer);root.Children.Add(status);Content=root;
        Loaded+=(_,_)=>
        {
            closing=false;AttachMainWindow();
        };
    }
    private Task WarmBlender()=>blenderStartup??=StartBlender();
    private async Task StartBlender()
    {
        try
        {
            blenderExecutable??=BlenderExecutablePicker.SelectExecutable();
            if(blenderExecutable==null){status.Text="Blender was not selected. Open Armour Asset Manager to select it later.";return;}
            blenderSessions??=new BlenderSessionPool();
            status.Text="Starting the shared Blender preview service...";
            await blenderSessions.WarmAsync(blenderExecutable);
            if(!closing&&!generating)status.Text="Blender is ready for Armour Asset Manager. Equipment edits save to app.sqlite3 only.";
        }
        catch(Exception ex){if(!closing)status.Text="Blender startup: "+ex.Message;}
    }
    private void EnsureStore()
    {
        if(store!=null)return;
        var interrupted=EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
        if(interrupted!=null)throw new InvalidOperationException("Recover the interrupted asset operation before opening equipment views: "+interrupted);
        store=new EquipmentStore(BootPaths.GameAssetsDir,gameDb,BootPaths.AppDatabase);
        EquipmentPreviewCleanup.Run(store.Root);
        host=new EquipmentHost(store,this);
        store.Saved+=()=>Dispatcher.BeginInvoke(new Action(()=>{if(closing)return;viewer?.Reload();foreach(var preview in setPreviews)preview.RefreshOrganization();}));
    }
    private void Open(bool isSheet)
    {
        try
        {
            EnsureStore();var window=isSheet?sheet:viewer;
            if(window!=null){window.WindowState=WindowState.Normal;window.Activate();return;}
            AttachMainWindow();
            // Independent top-level windows can move behind the main window.
            window=new EquipmentWindow(host!,store!,isSheet);
            if(isSheet)sheet=window;else viewer=window;
            window.Closed+=(_,_)=>{if(isSheet)sheet=null;else viewer=null;};window.Show();
            status.Text=$"{store!.Rows.Count} families. Edits save to app.sqlite3, not compact. Generate thumbnails after saving part changes.";
        }catch(Exception ex){status.Text=ex.Message;}
    }
    private void AttachMainWindow(Window? owner=null)
    {
        if(mainWindow!=null)return;mainWindow=Window.GetWindow(this)??owner;
        if(mainWindow!=null)mainWindow.Closing+=MainWindowClosing;
    }
    public Task OpenArmourAssetManagerAsync(Window? owner=null)
    {
        AttachMainWindow(owner);
        if(setPreviews.FirstOrDefault() is {} existing){existing.WindowState=WindowState.Normal;existing.Activate();return Task.CompletedTask;}
        return OpenAssetWindowAsync(null);
    }
    private void OpenSetPreview()=>_ = OpenAssetWindowAsync(null);
    private void OpenSetPreview(SharedFamilyFilter? filter)=>_ = OpenAssetWindowAsync(filter);
    private async Task OpenAssetWindowAsync(SharedFamilyFilter? filter)
    {
        try
        {
            await WarmBlender();if(closing)return;
            if(blenderExecutable==null){blenderStartup=null;return;}
            blenderSessions??=new BlenderSessionPool();
            EnsureStore();AttachMainWindow();
            var window=new SetPreviewWindow(store!,host!,router,++nextPreview,blenderSessions,blenderExecutable,filter);setPreviews.Add(window);window.NewPreviewRequested+=OpenSetPreview;window.RelatedPreviewRequested+=filter=>OpenSetPreview(filter);
            window.ApplyAssetsRequested+=ApplyGameAssets;window.Closed+=(_,_)=>setPreviews.Remove(window);window.Show();
        }catch(Exception ex){status.Text=ex.Message;}
    }
    private async void OpenTextures()
    {
        try{await WarmBlender();if(closing)return;EnsureStore();blenderSessions??=new BlenderSessionPool();var reviews=new ReviewStore(BootPaths.AppDatabase,"equipment-textures",Path.Combine(Path.GetDirectoryName(BootPaths.AppDatabase)!,"reviews","equipment-textures"),"texture-review.csv");var window=new TextureReviewWindow(store!,reviews,blenderSessions,blenderExecutable);textureReviews.Add(window);window.Closed+=(_,_)=>textureReviews.Remove(window);window.Show();}catch(Exception ex){status.Text=ex.Message;}
    }
    private void Refresh()
    {
        if(IsBusy){status.Text="Wait for pending work to finish.";return;}
        if(store?.HasUnsavedChanges==true){status.Text="Save changes or reset the sorter session before refreshing the baseline.";return;}
        if(IsBusy){status.Text="Wait for pending work to finish.";return;}
        if(setPreviews.Count>0||textureReviews.Count>0){status.Text="Close set-preview windows before refreshing the baseline.";return;}
        if(sheet!=null){status.Text="Close the equipment sheet before refreshing the baseline. Save its changes first.";return;}
        try
        {
            viewer?.Close();host?.Dispose();host=null;store=null;EnsureStore();status.Text="Compact baseline refreshed. Existing edited rows are preserved, including renamed families.";
        }catch(Exception ex){status.Text=ex.Message;}
    }
    private async void Generate(bool pieces)
    {
        if(generating||IsBusy)return;
        if(store?.HasUnsavedChanges==true){status.Text="Save changes before generating thumbnails from the sorter.";return;}
        if(sheet?.HasUnsavedChanges==true){status.Text="Save sheet edits before generating thumbnails.";return;}
        var last=new BlenderProgress(0,0,0,0,0);var label=pieces?"Equipment pieces":"Equipment thumbnails";
        var jobId="equipment-thumbnails";
        try
        {
            EnsureStore();var blender=blenderExecutable??=BlenderExecutablePicker.SelectExecutable();if(blender==null)return;
            store!.RefreshCatalogue();
            using var catalogueSnapshot=store.CatalogueSnapshot();var catalogue=pieces?JsonSerializer.SerializeToElement(PiecePreviewCache.Catalogue(catalogueSnapshot.RootElement)):catalogueSnapshot.RootElement;
            var total=catalogue.GetProperty("families").EnumerateArray().SelectMany(f=>f.GetProperty("entries").EnumerateArray()).Sum(e=>e.GetProperty("cells").EnumerateObject().Count());
            last=new(0,total,0,0,0);
            var output=pieces?Path.Combine(store.Root,"images","pieces"):store.Root;Directory.CreateDirectory(output);
            var input=Path.Combine(output,"thumbnail-request.json");
            File.WriteAllText(input,JsonSerializer.Serialize(new{gameRoot=store.GameRoot,output,catalogue,width=pieces?PiecePreviewCache.Size:240,height=pieces?PiecePreviewCache.Size:300}));
            generating=true;AttachMainWindow();status.Text="Blender is checking saved parts and dependency hashes. Only changed or missing thumbnails are rendered.";
            void Report(BlenderProgress p)
            {
                last=p;progressBar.Maximum=Math.Max(1,p.Total);progressBar.Value=p.Processed;
                processingCount.Text=$"{p.Processed:N0} / {p.Total:N0} processed | {p.Rendered:N0} rendered | {p.Reused:N0} reused | {p.Failed:N0} failed | {p.Warned:N0} warnings";
                router.Send(new EquipmentRenderProgress(jobId,label,p.Processed,p.Total,p.Rendered,p.Reused,p.Failed,true,p.Warned));
            }
            var workers=(int?)workerCount.SelectedItem??1;workerCount.IsEnabled=false;
            status.Text=$"Rendering with {workers} Blender workers. Cached images are reused.";
            Report(last);renderer=new BlenderRenderJob();
            await renderer.RunAsync(blender,input,output,new Progress<BlenderProgress>(Report),workers);
            store.RefreshCatalogue();viewer?.Reload();if(pieces)foreach(var preview in setPreviews)preview.RefreshPieceCache();status.Text=File.ReadAllText(Path.Combine(output,"thumbnail-summary.txt"));label+=" complete";
        }catch(Exception ex){status.Text=ex.Message;label+=" stopped";}
        finally
        {
            if(generating)router.Send(new EquipmentRenderProgress(jobId,label,last.Processed,last.Total,last.Rendered,last.Reused,last.Failed,false,last.Warned));
            renderer=null;generating=false;workerCount.IsEnabled=true;
        }
    }
    private void MainWindowClosing(object? sender,System.ComponentModel.CancelEventArgs e)
    {
        if(!e.Cancel && !CanClose())e.Cancel=true;
    }
    public string CaptureState()=>JsonSerializer.Serialize(new{Workers=(int?)workerCount.SelectedItem??1});
    public void RestoreState(string state)
    {
        using var doc=JsonDocument.Parse(state);
        if(doc.RootElement.TryGetProperty("Workers",out var value)&&new[]{1,2,4,6,8}.Contains(value.GetInt32()))workerCount.SelectedItem=value.GetInt32();
    }
    public bool CanClose()
    {
        if(IsBusy){status.Text="Cancel generation or wait before closing this module.";return false;}
        sheet?.Close();if(sheet!=null)return false;
        foreach(var preview in setPreviews.ToArray())preview.Close();
        foreach(var review in textureReviews.ToArray())review.Close();
        if(textureReviews.Count>0)return false;
        closing=true;
        viewer?.Close();host?.Dispose();host=null;store=null;
        blenderSessions?.Dispose();blenderSessions=null;blenderStartup=null;blenderExecutable=null;
        if(mainWindow!=null){mainWindow.Closing-=MainWindowClosing;mainWindow=null;}
        return true;
    }
}
