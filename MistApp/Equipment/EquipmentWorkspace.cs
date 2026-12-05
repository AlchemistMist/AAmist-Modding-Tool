// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using MistCore.Blender;
using MistCore.Review;
using MistUi.Blender;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MistCore.Db.Game;
using MistCore.Db.App;
using MistApp.Settings;
using MistModules.Contracts;

namespace MistApp.Equipment;
public sealed partial class EquipmentWorkspace : UserControl, IDataWindowSessionContent
{
    private readonly GameDatabase gameDb;
    private readonly Router router;
    private readonly AppDatabase? appDatabase;
    private readonly List<ArmourAssetWindow> setPreviews=[];
    private int nextPreview;
    private readonly List<TextureReviewWindow> textureReviews=[];
    private readonly ProgressBar progressBar=new(){Width=180,Height=14,Minimum=0,Maximum=1,Margin=new Thickness(8,0,8,0)};
    private readonly TextBlock processingCount=new(){VerticalAlignment=VerticalAlignment.Center};
    private EquipmentStore? store;
    private BlenderSessionPool? blenderSessions;
    private string? blenderExecutable;
    private Task? blenderStartup;
    private bool closing;

    private EquipmentHost? host;
    private LiveWearableCatalogue? liveCatalogue;
    private static string EquipmentCacheRoot => Path.Combine(Path.GetDirectoryName(BootPaths.AppDatabase)!, "equipment");
    private EquipmentWindow? viewer, sheet;
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(12)};
    private BlenderRenderJob? renderer;
    private bool generating;
    private Window? mainWindow;
    public bool IsBusy=>applyingAssets||store?.IsSessionBusy==true||generating||cleaningThumbnails||weaponWindow?.IsRendering==true||setPreviews.Any(w=>w.IsRendering);
    public EquipmentWorkspace(GameDatabase gameDb,Router router,AppDatabase? appDatabase=null)
    {
        this.gameDb=gameDb;this.router=router;this.appDatabase=appDatabase;
        assetApply.Progress+=message=>Dispatcher.BeginInvoke(new Action(()=>{if(applyingAssets&&reportingAssetProgress)status.Text=message;}));
        var root=new DockPanel();var bar=new WrapPanel{Margin=new Thickness(8)};DockPanel.SetDock(bar,Dock.Top);
        Add(UiText.Get("Equipment.Manager.AssetViewerButton"),()=>Open(false));Add(UiText.Get("Equipment.Manager.TextureReviewButton"),OpenTextures);Add(UiText.Get("Equipment.Manager.RecoverInterruptedApplyButton"),RecoverGameAssets);Add(UiText.Get("Equipment.Manager.GenerateEquipmentThumbnailsButton"),()=>Generate(ThumbnailKind.Equipment));Add(UiText.Get("Equipment.Manager.GenerateArmourThumbnailsButton"),()=>Generate(ThumbnailKind.Armour));Add(UiText.Get("Equipment.WeaponBrowser.GenerateThumbnailsButton"),GenerateWeaponThumbnails);Add(UiText.Get("Equipment.AssetBrowser.CleanUnusedThumbnailsButton"),CleanUnusedThumbnails);Add(UiText.Get("Equipment.AssetBrowser.CancelThumbnailGenerationButton"),CancelThumbnailGeneration);
        void Add(string label,Action action){var b=new Button{Content=label,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,0,6,0)};b.Click+=(_,_)=>action();bar.Children.Add(b);}
        root.Children.Add(bar);status.Text=UiText.Format("Equipment.Manager.CurrentGameSourceHint", BootPaths.GameAssetsDir);var footer=new StatusBar();DockPanel.SetDock(footer,Dock.Bottom);footer.Items.Add(progressBar);footer.Items.Add(processingCount);root.Children.Add(footer);root.Children.Add(status);Content=root;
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
            if(blenderExecutable==null){status.Text=UiText.Get("Equipment.Manager.BlenderNotSelectedHint");return;}
            blenderSessions??=new BlenderSessionPool();
            status.Text=UiText.Get("Equipment.Manager.StartingSharedBlenderStatus");
            await blenderSessions.WarmAsync(blenderExecutable);
            if(!closing&&!generating)status.Text=UiText.Get("Equipment.Manager.BlenderReadyForArmourBrowserStatus");
        }
        catch(Exception ex){if(!closing)status.Text=UiText.Format("Equipment.Manager.BlenderStartupError", ex.Message);}
    }
    private void EnsureStore()
    {
        if(store!=null)return;
        var interrupted=EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
        if(interrupted!=null)throw new InvalidOperationException(UiText.Format("Equipment.Manager.RecoverBeforeOpeningEquipmentError", interrupted));
        store=new EquipmentStore(BootPaths.GameAssetsDir,gameDb,BootPaths.AppDatabase);
        EquipmentPreviewCleanup.Run(store.Root);
        host=new EquipmentHost(store,this);
        store.Saved+=()=>Dispatcher.BeginInvoke(new Action(()=>{if(closing)return;viewer?.Reload();}));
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
            status.Text=UiText.Format("Equipment.Manager.FamiliesReadyStatus", store!.Rows.Count);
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
    private Task OpenAssetWindowAsync(SharedFamilyFilter? filter)
    {
        try
        {
            if(closing)return Task.CompletedTask;
            blenderSessions??=new BlenderSessionPool();
            AttachMainWindow();
            var interrupted=EquipmentApplyService.FindInterrupted(BootPaths.GameAssetsDir);
            if(interrupted!=null)throw new InvalidOperationException(UiText.Format("Equipment.Manager.RecoverBeforeOpeningEquipmentError", interrupted));
            liveCatalogue??=new LiveWearableCatalogue(BootPaths.GameAssetsDir,EquipmentCacheRoot,gameDb,BootPaths.AppDatabase);
            var window=new ArmourAssetWindow(liveCatalogue,router,++nextPreview,blenderSessions,blenderExecutable,filter);
            setPreviews.Add(window);
            window.NewPreviewRequested+=OpenSetPreview;
            window.RelatedPreviewRequested+=OpenSetPreview;
            window.LiveFilesRefreshed+=()=>{foreach(var preview in setPreviews)preview.RefreshLiveFiles();};
            window.CompactLinksChanged+=()=>{foreach(var preview in setPreviews)preview.RefreshCompactLinks();};
            window.Closed+=(_,_)=>{
                setPreviews.Remove(window);
                if(setPreviews.Count==0){liveCatalogue?.StopDependencyScan();liveCatalogue=null;}
            };
            window.Show();
        }catch(Exception ex){status.Text=ex.Message;}
        return Task.CompletedTask;
    }
    private async void OpenTextures()
    {
        try{await WarmBlender();if(closing)return;EnsureStore();blenderSessions??=new BlenderSessionPool();var reviews=new ReviewStore(BootPaths.AppDatabase,"equipment-textures",Path.Combine(Path.GetDirectoryName(BootPaths.AppDatabase)!,"reviews","equipment-textures"),"texture-review.csv");var window=new TextureReviewWindow(store!,reviews,blenderSessions,blenderExecutable);textureReviews.Add(window);window.Closed+=(_,_)=>textureReviews.Remove(window);window.Show();}catch(Exception ex){status.Text=ex.Message;}
    }
    private enum ThumbnailKind { Equipment, Armour, Weapon }
    private async void Generate(ThumbnailKind kind)
    {
        if(IsBusy){ReportThumbnailStatus(UiText.Get("Equipment.Thumbnails.WaitForCurrentEquipmentOperation"));return;}
        var pieces=kind==ThumbnailKind.Armour;
        var weapons=kind==ThumbnailKind.Weapon;
        if(kind==ThumbnailKind.Equipment&&store?.HasUnsavedChanges==true){status.Text=UiText.Get("Equipment.Thumbnails.SaveSorterChangesBeforeGeneration");return;}
        if(kind==ThumbnailKind.Equipment&&sheet?.HasUnsavedChanges==true){status.Text=UiText.Get("Equipment.Thumbnails.SaveSheetChangesBeforeGeneration");return;}
        var last=new BlenderProgress(0,0,0,0,0);var label=pieces?UiText.Get("Equipment.Thumbnails.ArmourJobLabel"):weapons?UiText.Get("Equipment.Thumbnails.WeaponJobLabel"):UiText.Get("Equipment.Thumbnails.EquipmentJobLabel");
        var jobId="equipment-thumbnails";
        try
        {
            var blender=blenderExecutable??=BlenderExecutablePicker.SelectExecutable();if(blender==null)return;
            var workers=appDatabase is null?BlenderPreferences.DefaultWorkers:BlenderPreferences.ReadWorkers(appDatabase);
            if(kind==ThumbnailKind.Equipment){EnsureStore();store!.RefreshCatalogue();}
            generating=true;
            renderer=new BlenderRenderJob();
            if(weapons)ReportThumbnailStatus(UiText.Get("Equipment.Thumbnails.ScanItemModelsStatus"));
            using var catalogueSnapshot=pieces
                ? await Task.Run(()=>new LiveWearableCatalogue(BootPaths.GameAssetsDir,EquipmentCacheRoot,gameDb,BootPaths.AppDatabase).Snapshot())
                : weapons ? null : store!.CatalogueSnapshot();
            var catalogue=pieces ? JsonSerializer.SerializeToElement(PiecePreviewCache.Catalogue(catalogueSnapshot!.RootElement,publishByCdf:true))
                : weapons ? await Task.Run(() => WeaponRenderCatalogue()) : catalogueSnapshot!.RootElement;
            var total=catalogue.GetProperty("families").EnumerateArray().SelectMany(f=>f.GetProperty("entries").EnumerateArray()).Sum(e=>e.GetProperty("cells").EnumerateObject().Count());
            last=new(0,total,0,0,0);
            if(weapons && total==0)throw new InvalidOperationException(UiText.Get("Equipment.Thumbnails.NoItemModelsToRender"));
            var output=pieces?Path.Combine(EquipmentCacheRoot,"images","pieces"):weapons?WeaponCache:store!.Root;Directory.CreateDirectory(output);
            var input=Path.Combine(output,"thumbnail-request.json");
            File.WriteAllText(input,JsonSerializer.Serialize(new{gameRoot=BootPaths.GameAssetsDir,output,catalogue,width=pieces||weapons?PiecePreviewCache.Size:240,height=pieces||weapons?PiecePreviewCache.Size:300}));
            AttachMainWindow();status.Text=pieces?UiText.Get("Equipment.Thumbnails.CheckWearableFilesAndDatesStatus"):UiText.Get("Equipment.Thumbnails.CheckAssetPathsAndHashesStatus");
            void Report(BlenderProgress p)
            {
                last=p;progressBar.Maximum=Math.Max(1,p.Total);progressBar.Value=p.Processed;
                processingCount.Text=UiText.Format("Equipment.Thumbnails.ProgressCounts", p.Processed, p.Total, p.Rendered, p.Reused, p.Failed, p.Warned);
                if(weapons)weaponWindow?.Report(processingCount.Text);
                router.Send(new EquipmentRenderProgress(jobId,label,p.Processed,p.Total,p.Rendered,p.Reused,p.Failed,true,p.Warned));
            }
            status.Text=UiText.Format("Equipment.Thumbnails.RenderingWithWorkersStatus", workers);
            Report(last);
            await renderer.RunAsync(blender,input,output,new Progress<BlenderProgress>(Report),workers);
            if(pieces){foreach(var preview in setPreviews)preview.RefreshPieceCache();}
            else if(!weapons){store!.RefreshCatalogue();viewer?.Reload();}
            status.Text=UiText.Format("Equipment.Thumbnails.ProgressCounts",last.Processed,last.Total,last.Rendered,last.Reused,last.Failed,last.Warned);
            if(weapons)weaponWindow?.Report(status.Text);
            label=UiText.Format("Equipment.Thumbnails.JobCompletedStatus", label);
        }catch(Exception ex){status.Text=ex.Message;if(weapons)weaponWindow?.Report(ex.Message);label=UiText.Format("Equipment.Thumbnails.JobStoppedStatus", label);}
        finally
        {
            if(generating)router.Send(new EquipmentRenderProgress(jobId,label,last.Processed,last.Total,last.Rendered,last.Reused,last.Failed,false,last.Warned));
            if(weapons && generating)weaponWindow?.RefreshThumbnails();
            renderer=null;generating=false;
        }
    }
    private void MainWindowClosing(object? sender,System.ComponentModel.CancelEventArgs e)
    {
        if(!e.Cancel && !CanClose())e.Cancel=true;
    }
    public string CaptureState()=> "{}";
    public void RestoreState(string state)
    {
        if(appDatabase is null)return;
        using var doc=JsonDocument.Parse(state);
        if(doc.RootElement.ValueKind==JsonValueKind.Object&&doc.RootElement.TryGetProperty("Workers",out var value)
            &&value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out var workers))
            BlenderPreferences.ImportLegacyWorkers(appDatabase,workers);
    }
    public bool CanClose()
    {
        if(IsBusy){status.Text=UiText.Get("Equipment.Thumbnails.CancelOrWaitBeforeClosing");return false;}
        sheet?.Close();if(sheet!=null)return false;
        foreach(var preview in setPreviews.ToArray())preview.Close();
        weaponWindow?.Close();
        foreach(var review in textureReviews.ToArray())review.Close();
        if(textureReviews.Count>0)return false;
        closing=true;
        viewer?.Close();host?.Dispose();host=null;store=null;
        blenderSessions?.Dispose();blenderSessions=null;blenderStartup=null;blenderExecutable=null;
        if(mainWindow!=null){mainWindow.Closing-=MainWindowClosing;mainWindow=null;}
        return true;
    }
}
