// Author: AAmistAI
using System.IO;
using MistCore.Localisation;
using MistCore.Blender;
using MistUi.Blender;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using MistModules.Contracts;
using PromptTargetContext=MistUi.PromptContext.PromptContext;
namespace MistApp.Equipment;
public sealed partial class SetPreviewWindow : Window
{
    private readonly WebView2 web=new(){AllowExternalDrop=true};
    private readonly BlenderFrameView viewport=new(){Visibility=Visibility.Hidden};
    private readonly Canvas viewportLayer=new();
    private bool viewportVisible;
    private readonly string id=Guid.NewGuid().ToString("N");
    private readonly LiveWearableCatalogue live;
    private readonly AssetHoverDetailsCache modelReferences=new();
    private readonly EquipmentHost host;
    private readonly Dictionary<WearableReviewMode,WearableReviewWindow> reviews=new();
    private readonly LiveFamilyDraft familyDraft=new();
    private LiveFamilyDraftWindow? familyDraftWindow;
    private bool stagingGridDraft;
    private IReadOnlyList<PreviewPart> displayedParts=[];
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
    public event Action? LiveFilesRefreshed;
    public event Action<SharedFamilyFilter>? RelatedPreviewRequested;
    public void RefreshLiveFiles()
    {
        Post(new{kind="organizationUpdated"});
        foreach(var review in reviews.Values)review.RefreshFindings();
    }
    public void RefreshCompactLinks()
    {
        Post(new{kind="organizationUpdated"});
        if(reviews.TryGetValue(WearableReviewMode.Compact,out var review))review.RefreshFindings();
    }
    public void RefreshPieceCache()=>Post(new{kind="pieceCacheUpdated"});
    internal SetPreviewWindow(LiveWearableCatalogue live,EquipmentHost host,Router router,int number,BlenderSessionPool? sessions=null,string? executable=null,SharedFamilyFilter? sharedFilter=null)
    {
        this.live=live;this.host=host;this.router=router;
        ownsBlenderSessions=sessions==null;blenderSessions=sessions??new BlenderSessionPool();blenderLease=blenderSessions.Acquire();blenderExecutable=executable;
        Title=UiText.Format("EquipmentPanel.ArmourManagerWindowTitle",number);
        if(sharedFilter!=null)Title=sharedFilter.IncludeDiffuse?UiText.Format("EquipmentPanel.SharedChrAndDiffuseTitleSuffix",Title):UiText.Format("EquipmentPanel.SharedChrTitleSuffix",Title);Width=1350;Height=900;Topmost=false;
        var root=new Grid();root.Children.Add(web);viewportLayer.Children.Add(viewport);root.Children.Add(viewportLayer);Content=root;
        PromptTargetContext.SetProvider(viewport,(_,fields)=>
        {
            fields.Add("View","Assembled armour preview");
            foreach(var piece in displayedParts)fields.Add("CDF ("+piece.Part+")",piece.Cdf);
        });
        Loaded+=async(_,_)=>
        {
            try
            {
                // Warm on opening the preview as well, including a second independent window.
                viewport.Attach(native.Frames);blenderStartup=StartBlender();
                await web.EnsureCoreWebView2Async();if(closed)return;
                await WebPanelLanguage.ConfigureAsync(web.CoreWebView2);if(closed)return;
                // Editable text keeps its native menu; the wearable grid draws its own.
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
                        if(kind=="openFamilyDraft")
                        {
                            var path=message.TryGetProperty("cdf",out var selected)&&selected.ValueKind==JsonValueKind.String?selected.GetString():null;
                            var mode=message.TryGetProperty("scope",out var requestedScope)&&Enum.TryParse<LiveDraftScope>(requestedScope.GetString(),out var parsed)?parsed:LiveDraftScope.Set;
                            await OpenFamilyDraft(path,mode);
                            return;
                        }
                        if(kind is "stageSlotDraft" or "stageFamilyReorder")
                        {
                            await StageGridDraft(kind,message);
                            return;
                        }
                        if(kind is "textureMaps" or "textureImage" or "textureUv")
                        {
                            await HandleTextureAsync(kind,message);
                            return;
                        }
                        if(kind is "inspectWearable" or "reviewCompact" or "reviewAssetWarnings")
                        {
                            var mode=kind=="inspectWearable"?WearableReviewMode.Dependencies:
                                kind=="reviewCompact"?WearableReviewMode.Compact:WearableReviewMode.Warnings;
                            OpenReview(mode,message.TryGetProperty("cdf",out var requested)&&requested.ValueKind==JsonValueKind.String?requested.GetString():null);
                            return;
                        }
                        if(kind is "openSharedFamilies" or "findSharedFamilies")
                        {
                            var filter=new SharedFamilyFilter(message.GetProperty("cdf").GetString()!,message.GetProperty("context").GetString()!,message.GetProperty("family").GetString()!,message.GetProperty("includeDiffuse").GetBoolean());
                            if(kind=="openSharedFamilies"){RelatedPreviewRequested?.Invoke(filter);return;}
                            try
                            {
                                var matches=await Task.Run(()=>
                                {
                                    using var snapshot=live.Snapshot();
                                    return live.SharedAssets.Find(live.GameRoot,snapshot.RootElement,filter);
                                });
                                Post(new{kind="sharedFamilies",matches,revision=message.GetProperty("revision").GetString()});
                            }
                            catch(Exception ex){Post(new{kind="sharedFamiliesError",message=ex.Message});}
                            return;
                        }
                        if(kind=="getAssetHoverDetails")
                        {
                            var cdf=message.GetProperty("cdf").GetString()!;
                            var hoverRevision=message.TryGetProperty("revision",out var requestRevision)?requestRevision.GetString():null;
                            var details=await Task.Run(()=>
                            {
                                var reference=modelReferences.Read(live.GameRoot,cdf);
                                var ownership=live.Ownership(cdf,reference);
                                object? thumbnail=null;
                                try
                                {
                                    if(live.Thumbnail(cdf) is {} image)
                                        thumbnail=new{image=image.Image,warnings=image.Warnings};
                                }
                                catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
                                {
                                    // A stale or unavailable thumbnail must not hide the actual CHR/MTL links.
                                }
                                return new{kind="assetHoverDetails",cdf,reference,ownership,thumbnail,compact=live.CompactLink(cdf),revision=hoverRevision};
                            });
                            Post(details);return;
                        }
                        if(kind=="newSetPreview"){NewPreviewRequested?.Invoke();return;}
                        if(kind=="refreshLiveFiles")
                        {
                            organizing=true;
                            await Task.Run(live.Refresh);
                            LiveFilesRefreshed?.Invoke();
                            return;
                        }
                        if(kind is "organize" or "saveSession" or "resetSession" or "undoSession" or "redoSession" or "comment" or "makeChrOwner" or "applyGameAssets")
                        {
                            organizing=true;
                            throw new InvalidOperationException(UiText.Get("EquipmentPanel.LiveInventoryReadOnly"));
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
                        if(message.TryGetProperty("single",out var single)&&single.GetBoolean())throw new ArgumentException(UiText.Get("EquipmentPanel.SelectPiecesToAssembleSet"));
                        var parts=message.GetProperty("parts").EnumerateArray().Select(p=>new PreviewPart(p.GetProperty("part").GetString()!,p.GetProperty("cdf").GetString()!)).ToArray();
                        if(parts.Length>0)
                        {
                            using var catalogue=await Task.Run(live.Snapshot);
                            SetPreviewPlan.Create(catalogue.RootElement,context,parts,false);
                            parts=parts.Where(part=>!live.IsBlankCdf(part.Cdf)).ToArray();
                        }
                        var requestId=message.GetProperty("requestId").GetString()!;
                        await Render(parts,requestId,message.TryGetProperty("fit",out var fit)&&fit.GetBoolean());
                    }
                    catch(Exception ex){Post(new{kind=organizing?"organizationError":"previewError",message=ex.Message});}
                };
                var query=sharedFilter==null?"":"?relatedCdf="+Uri.EscapeDataString(sharedFilter.Cdf)+"&relatedContext="+Uri.EscapeDataString(sharedFilter.Context)+"&relatedFamily="+Uri.EscapeDataString(sharedFilter.Family)+"&relatedDiffuse="+sharedFilter.IncludeDiffuse.ToString().ToLowerInvariant();
                web.Source=new Uri(host.Url+"set-preview.html"+query);
            }catch(Exception ex){if(!closed)MessageBox.Show(ex.Message,UiText.Get("EquipmentPanel.SetPreviewErrorTitle"));}
        };
        Closed+=(_,_)=>{closed=true;foreach(var review in reviews.Values.ToArray())review.Close();renderCancellation?.Cancel();if(rendering)native.Stop();textureLease?.Dispose();viewport.Dispose();blenderLease.Dispose();if(ownsBlenderSessions)blenderSessions.Dispose();web.Dispose();};
    }
    private async Task OpenFamilyDraft(string? cdf,LiveDraftScope scope)
    {
        if(familyDraftWindow==null)
        {
            // Keep the right-hand Blender and texture panes visible while
            // the modeless draft grid is in front of the manager.
            familyDraftWindow=new(live,familyDraft){Owner=this,WindowStartupLocation=WindowStartupLocation.Manual};
            familyDraftWindow.Left=Left;
            familyDraftWindow.Top=Top;
            familyDraftWindow.Width=Math.Clamp(ActualWidth*.66,familyDraftWindow.MinWidth,familyDraftWindow.Width);
            familyDraftWindow.Closed+=(_,_)=>familyDraftWindow=null;
            familyDraftWindow.DraftChanged+=()=>PostDraftState();
            familyDraftWindow.PreviewRequested+=source=>Post(new{kind="previewDraftPiece",cdf=source});
            familyDraftWindow.Show();
        }
        if(familyDraftWindow.WindowState==WindowState.Minimized)familyDraftWindow.WindowState=WindowState.Normal;
        familyDraftWindow.Activate();
        await familyDraftWindow.FocusAsync(cdf,scope);
    }
    private async Task StageGridDraft(string kind,JsonElement message)
    {
        if(stagingGridDraft||familyDraftWindow?.IsReviewing==true)
        {
            PostDraftState(UiText.Get("EquipmentPanel.WaitForDraftOperation"));
            return;
        }
        stagingGridDraft=true;
        try
        {
            var source=message.GetProperty("sourceCdf").GetString();
            var target=message.GetProperty("targetCdf").GetString();
            var revision=message.GetProperty("revision").GetString()??"";
            var pieces=await Task.Run(()=>live.DraftPieces(revision));
            if(closed)return;
            if(familyDraftWindow?.IsReviewing==true)throw new InvalidOperationException(UiText.Get("EquipmentPanel.CloseDraftReviewBeforeChanges"));
            LiveDraftPiece Get(string? path)=>pieces.FirstOrDefault(p=>p.Path.Equals(path,StringComparison.OrdinalIgnoreCase))
                ??throw new InvalidOperationException(UiText.Get("EquipmentPanel.PieceNoLongerInCatalogue"));
            if(kind=="stageSlotDraft")familyDraft.StageSlot(pieces,Get(source),Get(target));
            else familyDraft.StageReorder(pieces,Get(source),Get(target));
            familyDraftWindow?.RefreshGrid();
            PostDraftState(UiText.Get("EquipmentPanel.DraftStagedStatus"));
        }
        catch(Exception error){PostDraftState(error.Message);}
        finally{stagingGridDraft=false;}
    }
    private void PostDraftState(string? note=null)=>Post(new{kind="familyDraftState",moves=familyDraft.Moves,note});
    private void OpenReview(WearableReviewMode mode,string? path)
    {
        if(reviews.TryGetValue(mode,out var open))
        {
            open.FocusCdf(path);
            if(open.WindowState==WindowState.Minimized)open.WindowState=WindowState.Normal;
            open.Activate();
            return;
        }
        var review=new WearableReviewWindow(live,mode,path){WindowStartupLocation=WindowStartupLocation.CenterOwner,Owner=this};
        review.LinksChanged+=()=>CompactLinksChanged?.Invoke();
        reviews.Add(mode,review);
        review.Closed+=(_,_)=>reviews.Remove(mode);
        review.Show();
    }
    public event Action? CompactLinksChanged;
    private async Task StartBlender()
    {
        try
        {
            blenderExecutable??=BlenderExecutablePicker.SelectExecutable();
            if(blenderExecutable!=null)await native.StartAsync(blenderExecutable);
        }
        catch(Exception ex){Post(new{kind="previewError",message=UiText.Format("EquipmentPanel.BlenderStartupFailed",ex.Message)});}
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
        if(parts.Count==0&&!native.IsOpen){displayedParts=[];Post(new{kind="previewReady",requestId,native=true,warnings=Array.Empty<string>()});return;}
        var blender=blenderExecutable??=BlenderExecutablePicker.SelectExecutable();
        if(blender==null){Post(new{kind="previewError",requestId,message=UiText.Get("EquipmentPanel.MissingBlenderExecutable")});return;}
        var label=Title;var jobId="set-"+id;var succeeded=false;rendering=true;
        using var cancellation=new CancellationTokenSource();renderCancellation=cancellation;
        router.Send(new EquipmentRenderProgress(jobId,label,0,1,0,0,0,true));Post(new{kind="previewProgress",requestId,processed=0,total=1});
        try
        {
            if(blenderStartup!=null)await blenderStartup;
            cancellation.Token.ThrowIfCancellationRequested();
            string[] warnings=[];viewport.PrepareFrame();
            await native.UpdateAsync(blender,live.GameRoot,parts.Select(p=>new BlenderAsset(p.Cdf,p.Part)).ToArray(),fit||firstUpdate,value=>warnings=value,snapshot:false);
            if(native.HasVisibleGeometry)firstUpdate=false;
            if(closed)return;
            // Empty/missing outfits deliberately publish no frame. Do not time out and kill a healthy worker.
            if(native.HasVisibleGeometry)await native.Frames.WaitForGenerationAsync(native.LastSceneGeneration,TimeSpan.FromSeconds(15),cancellation.Token,()=>native.IsOpen);
            displayedParts=native.HasVisibleGeometry?parts:[];
            viewport.Visibility=viewportVisible&&native.HasVisibleGeometry?Visibility.Visible:Visibility.Hidden;UpdateBrowserClip();
            Post(new{kind="previewReady",requestId,native=true,hasGeometry=native.HasVisibleGeometry,warnings});succeeded=true;
        }
        catch(TimeoutException ex){native.Stop();Post(new{kind="previewError",requestId,message=ex.Message});}
        catch(OperationCanceledException){Post(new{kind="previewError",requestId,message=UiText.Get("EquipmentPanel.PreviewCancelled")});}
        catch(Exception ex){Post(new{kind="previewError",requestId,message=ex.Message});}
        finally
        {
            renderCancellation=null;viewport.FinishFrame();rendering=false;router.Send(new EquipmentRenderProgress(jobId,succeeded?UiText.Format("EquipmentPanel.PreviewCompleteProgress",label):UiText.Format("EquipmentPanel.PreviewStoppedProgress",label),succeeded?1:0,1,succeeded?1:0,0,succeeded?0:1,false));
        }
    }
}
