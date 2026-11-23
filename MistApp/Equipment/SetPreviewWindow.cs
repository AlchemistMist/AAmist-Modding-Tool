// Author: AAmistAI
using System.IO;
using MistCore.Blender;
using MistUi.Blender;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using MistModules.Contracts;
namespace MistApp.Equipment;
public sealed class SetPreviewWindow : Window
{
    private readonly WebView2 web=new(){AllowExternalDrop=true};
    private readonly BlenderFrameView viewport=new(){Visibility=Visibility.Hidden};
    private readonly Canvas viewportLayer=new();
    private bool viewportVisible;
    private readonly string id=Guid.NewGuid().ToString("N");
    private readonly EquipmentStore store;
    private readonly AssetHoverDetailsCache modelReferences=new();
    private readonly EquipmentHost host;
    private readonly Router router;
    private readonly BlenderSessionPool blenderSessions;
    private readonly BlenderSessionLease blenderLease;
    private readonly bool ownsBlenderSessions;
    private NativeBlenderSession native=>blenderLease.Session;
    private string? blenderExecutable;
    private Task? blenderStartup;
    private bool firstUpdate=true;
    private bool rendering;
    private CancellationTokenSource? renderCancellation;
    private bool closed;
    public bool IsRendering=>rendering;
    public event Action? NewPreviewRequested;
    public event Action? ApplyAssetsRequested;
    public event Action<SharedFamilyFilter>? RelatedPreviewRequested;
    public void RefreshOrganization()=>Post(new{kind="organizationUpdated"});
    public void RefreshPieceCache()=>Post(new{kind="pieceCacheUpdated"});
    public SetPreviewWindow(EquipmentStore store,EquipmentHost host,Router router,int number,BlenderSessionPool? sessions=null,string? executable=null,SharedFamilyFilter? sharedFilter=null)
    {
        this.store=store;this.host=host;this.router=router;
        ownsBlenderSessions=sessions==null;blenderSessions=sessions??new BlenderSessionPool();blenderLease=blenderSessions.Acquire();blenderExecutable=executable;
        Title=$"Armour Asset Manager - {number}"+(sharedFilter==null?"":sharedFilter.IncludeDiffuse?" - Shared CHR + diffuse":" - Shared CHR");Width=1350;Height=900;Topmost=false;
        var root=new Grid();root.Children.Add(web);viewportLayer.Children.Add(viewport);root.Children.Add(viewportLayer);Content=root;
        Loaded+=async(_,_)=>
        {
            try
            {
                // Warm on opening the preview as well, including a second independent window.
                viewport.Attach(native.Frames);blenderStartup=StartBlender();
                await web.EnsureCoreWebView2Async();if(closed)return;
                await MistApp.PromptContext.WebPromptMenus.InstallAsync(web.CoreWebView2,this,host.Url);
                if(closed)return;
                web.CoreWebView2.NavigationStarting+=(_,e)=>{if(!e.Uri.StartsWith(host.Url,StringComparison.Ordinal))e.Cancel=true;};
                web.CoreWebView2.WebMessageReceived+=async(_,e)=>
                {
                    var organizing=false;
                    try
                    {
                        using var doc=JsonDocument.Parse(e.WebMessageAsJson);var message=doc.RootElement;
                        var kind=message.GetProperty("kind").GetString();
                        if(MistApp.PromptContext.WebPromptMenus.TryCopy(kind,message,this,e.Source,host.Url))return;
                        if(kind is "openSharedFamilies" or "findSharedFamilies")
                        {
                            var filter=new SharedFamilyFilter(message.GetProperty("cdf").GetString()!,message.GetProperty("context").GetString()!,message.GetProperty("family").GetString()!,message.GetProperty("includeDiffuse").GetBoolean());
                            if(kind=="openSharedFamilies"){RelatedPreviewRequested?.Invoke(filter);return;}
                            try
                            {
                                var matches=await Task.Run(()=>
                                {
                                    using var snapshot=store.CatalogueSnapshot();
                                    return store.SharedAssets.Find(store.GameRoot,snapshot.RootElement,filter);
                                });
                                Post(new{kind="sharedFamilies",matches,revision=message.GetProperty("revision").GetString()});
                            }
                            catch(Exception ex){Post(new{kind="sharedFamiliesError",message=ex.Message});}
                            return;
                        }
                        if(kind=="getAssetHoverDetails")
                        {
                            var cdf=message.GetProperty("cdf").GetString()!;
                            var reference=await Task.Run(()=>modelReferences.Read(store.GameRoot,cdf));
                            Post(new{kind="assetHoverDetails",cdf,reference,ownership=store.CurrentOwnership(cdf,reference),owner=store.PlannedChrOwner(reference.ChrKey),revision=message.TryGetProperty("revision",out var hoverRevision)?hoverRevision.GetString():null});return;
                        }
                        if(kind=="newSetPreview"){NewPreviewRequested?.Invoke();return;}
                        if(kind=="applyGameAssets"){ApplyAssetsRequested?.Invoke();return;}
                        if(kind=="getChanges")
                        {organizing=true;
                            Post(new{kind="changes",changes=store.Changes(message.TryGetProperty("before",out var before)?before.GetInt64():long.MaxValue)});return;
                        }
                        if(kind=="getSessionHistory"){Post(new{kind="sessionHistory",entries=await Task.Run(store.SessionHistory)});return;}
                        if(kind is "organize" or "saveSession" or "resetSession" or "undoSession" or "redoSession" or "comment" or "makeChrOwner")
                        {organizing=true;
                            string? Value(string name)=>message.TryGetProperty(name,out var value)&&value.ValueKind!=JsonValueKind.Null?value.GetString():null;
                            var expected=Value("revision");
                            var outcome=await store.RunSessionCommandAsync(expected,()=>{
                                if(kind=="organize"){
                                    if(message.TryGetProperty("dragRevision",out var dragRevision)){if(Value("dragWorkspace")!=host.Url.TrimEnd('/'))throw new ArgumentException("Use sorter windows from the same Equipment Manager.");store.AssertRevision(dragRevision.GetString());}
                                    store.Organize(Value("operation")??"",Value("rowId")??"",Value("assetId"),Value("targetRowId"),Value("name"),message.TryGetProperty("swap",out var swap)&&swap.GetBoolean(),Value("gender"),Value("placement"));
                                }else if(kind=="makeChrOwner")store.MakeChrOwner(Value("assetId")??"",Value("cdf")??"");else if(kind=="saveSession")store.SaveChanges();else if(kind=="resetSession")store.ResetSession();else if(kind=="undoSession")store.UndoSession();else if(kind=="redoSession")store.RedoSession();else store.SetComment(Value("subjectKind")??"",Value("subjectId")??"",Value("note")??"",Value("action")??"");
                            });
                            Post(new{kind="sessionCommandAccepted",command=kind,requestId=Value("requestId")});if(!outcome.Changed)Post(new{kind="organizationUpdated"});return;
                        }
                        if(kind=="viewportLayout")
                        {
                            var scale=web.ActualWidth/Math.Max(1,message.GetProperty("pageWidth").GetDouble());
                            double Bound(string key,double max)=>Math.Clamp(message.GetProperty(key).GetDouble()*scale,0,Math.Max(0,max));
                            Canvas.SetLeft(viewport,Bound("x",ActualWidth));Canvas.SetTop(viewport,Bound("y",ActualHeight));
                            viewport.Width=Bound("width",ActualWidth);viewport.Height=Bound("height",ActualHeight);
                            viewportVisible=message.GetProperty("visible").GetBoolean();
                            viewport.Visibility=viewportVisible&&native.HasVisibleGeometry&&viewport.IsAttached?Visibility.Visible:Visibility.Hidden;
                            UpdateBrowserClip();
                            return;
                        }
                        if(kind=="cancelPreview"){renderCancellation?.Cancel();viewport.Visibility=Visibility.Hidden;UpdateBrowserClip();native.Stop();return;}
                        if(kind!="renderPreview"||rendering)return;
                        var context=message.GetProperty("context").GetString()!;
                        if(message.TryGetProperty("single",out var single)&&single.GetBoolean())throw new ArgumentException("Select pieces in the grid to assemble a set.");
                        var parts=message.GetProperty("parts").EnumerateArray().Select(p=>new PreviewPart(p.GetProperty("part").GetString()!,p.GetProperty("cdf").GetString()!)).ToArray();
                        if(parts.Length>0){using var catalogue=await Task.Run(store.CatalogueSnapshot);SetPreviewPlan.Create(catalogue.RootElement,context,parts,false);}
                        var requestId=message.GetProperty("requestId").GetString()!;
                        await Render(parts,requestId,message.TryGetProperty("fit",out var fit)&&fit.GetBoolean());
                    }
                    catch(Exception ex){Post(new{kind=organizing?"organizationError":"previewError",message=ex.Message});}
                };
                var query=sharedFilter==null?"":"?relatedCdf="+Uri.EscapeDataString(sharedFilter.Cdf)+"&relatedContext="+Uri.EscapeDataString(sharedFilter.Context)+"&relatedFamily="+Uri.EscapeDataString(sharedFilter.Family)+"&relatedDiffuse="+sharedFilter.IncludeDiffuse.ToString().ToLowerInvariant();
                web.Source=new Uri(host.Url+"set-preview.html"+query);
            }catch(Exception ex){if(!closed)MessageBox.Show(ex.Message,"Set preview");}
        };
        Closed+=(_,_)=>{closed=true;renderCancellation?.Cancel();if(rendering)native.Stop();viewport.Dispose();blenderLease.Dispose();if(ownsBlenderSessions)blenderSessions.Dispose();web.Dispose();};
    }
    private async Task StartBlender()
    {
        try
        {
            blenderExecutable??=BlenderExecutablePicker.SelectExecutable();
            if(blenderExecutable!=null)await native.StartAsync(blenderExecutable);
        }
        catch(Exception ex){Post(new{kind="previewError",message="Blender startup: "+ex.Message});}
    }
    private void UpdateBrowserClip()
    {
        var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(web);
        var bounds=viewport.Visibility==Visibility.Visible?new Rect(Canvas.GetLeft(viewport)*dpi.DpiScaleX,Canvas.GetTop(viewport)*dpi.DpiScaleY,viewport.Width*dpi.DpiScaleX,viewport.Height*dpi.DpiScaleY):(Rect?)null;
        NativeViewportOcclusion.ClipBrowser(web.Handle,bounds);
    }
    private void Post(object message){if(!closed&&web.CoreWebView2!=null)web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));}
    private async Task Render(IReadOnlyList<PreviewPart> parts,string requestId,bool fit)
    {
        if(parts.Count==0&&!native.IsOpen){Post(new{kind="previewReady",requestId,native=true,warnings=Array.Empty<string>()});return;}
        var blender=blenderExecutable??=BlenderExecutablePicker.SelectExecutable();
        if(blender==null){Post(new{kind="previewError",requestId,message="No Blender executable selected."});return;}
        var label=Title;var jobId="set-"+id;var succeeded=false;rendering=true;
        using var cancellation=new CancellationTokenSource();renderCancellation=cancellation;
        router.Send(new EquipmentRenderProgress(jobId,label,0,1,0,0,0,true));Post(new{kind="previewProgress",requestId,processed=0,total=1});
        try
        {
            if(blenderStartup!=null)await blenderStartup;
            cancellation.Token.ThrowIfCancellationRequested();
            string[] warnings=[];viewport.PrepareFrame();
            await native.UpdateAsync(blender,store.GameRoot,parts.Select(p=>new BlenderAsset(p.Cdf,p.Part)).ToArray(),fit||firstUpdate,value=>warnings=value,snapshot:false);
            if(native.HasVisibleGeometry)firstUpdate=false;
            if(closed)return;
            // Empty/missing outfits deliberately publish no frame. Do not time out and kill a healthy worker.
            if(native.HasVisibleGeometry)await native.Frames.WaitForGenerationAsync(native.LastSceneGeneration,TimeSpan.FromSeconds(15),cancellation.Token,()=>native.IsOpen);
            viewport.Visibility=viewportVisible&&native.HasVisibleGeometry?Visibility.Visible:Visibility.Hidden;UpdateBrowserClip();
            Post(new{kind="previewReady",requestId,native=true,hasGeometry=native.HasVisibleGeometry,warnings});succeeded=true;
        }
        catch(TimeoutException ex){native.Stop();Post(new{kind="previewError",requestId,message=ex.Message});}
        catch(OperationCanceledException){Post(new{kind="previewError",requestId,message="Preview update cancelled."});}
        catch(Exception ex){Post(new{kind="previewError",requestId,message=ex.Message});}
        finally
        {
            renderCancellation=null;viewport.FinishFrame();rendering=false;router.Send(new EquipmentRenderProgress(jobId,label+(succeeded?" complete":" stopped"),succeeded?1:0,1,succeeded?1:0,0,succeeded?0:1,false));
        }
    }
}
