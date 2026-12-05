// Author: AAmistAI
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace MistCore.Blender;
public sealed class NativeBlenderSession : IDisposable
{
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window,int command);
    private readonly BlenderScratch scratch=new();
    public BlenderFrameChannel Frames {get;}=new();
    private readonly SemaphoreSlim serial=new(1,1);
    private Process? process;
    public IntPtr WindowHandle {get;private set;}
    private Timer? heartbeat;
    private bool disposed;
    private readonly object lifecycle=new();
    private CancellationTokenSource lifetime=new();
    public string ViewportMetricsPath=>Path.Combine(scratch.DirectoryPath,"viewport-metrics.json");
    public long LastSceneGeneration {get;private set;}
    public bool HasVisibleGeometry {get;private set;}
    public int? ProcessId{get{lock(lifecycle)return IsOpen?process!.Id:null;}}
    public bool IsOpen{get{lock(lifecycle)return process is {HasExited:false};}}
    public async Task<string> UpdateAsync(string blender,string gameRoot,IReadOnlyList<BlenderAsset> parts,bool fit,Action<string[]> warnings,bool snapshot=true,bool stableOrbit=false,double[]? previewPose=null)
    {
        await serial.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            await EnsureStartedAsync(blender).ConfigureAwait(false);
            return await RequestAsync(new{gameRoot,fit,snapshot,stableOrbit,previewPose,parts=parts.Select(p=>new{part=p.Key,cdf=p.Path})},warnings).ConfigureAwait(false);
        }
        catch(Exception ex)when(ex is IOException or TimeoutException){if(!disposed)Stop();throw;}
        finally{serial.Release();}
    }
    public async Task StartAsync(string blender)
    {
        await serial.WaitAsync().ConfigureAwait(false);
        try{ObjectDisposedException.ThrowIf(disposed,this);await EnsureStartedAsync(blender).ConfigureAwait(false);}
        catch{if(!disposed)Stop();throw;}
        finally{serial.Release();}
    }
    private async Task EnsureStartedAsync(string blender)
    {
        Process worker;CancellationToken token;
        lock(lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(IsOpen)return;
            StopLocked();
            var start=new ProcessStartInfo(blender){UseShellExecute=false,WindowStyle=ProcessWindowStyle.Minimized,CreateNoWindow=true};
            foreach(var arg in new[]{"--factory-startup","--window-border","--window-geometry","0","0","800","600","--no-window-focus","--python",BlenderRuntime.ScriptPath("native_asset_session.py"),"--",scratch.DirectoryPath})start.ArgumentList.Add(arg);
            start.Environment["MIST_FRAME_MAP"]=Frames.Name;
            worker=Process.Start(start)??throw new IOException("Could not start the Blender preview worker.");
            process=worker;token=lifetime.Token;
            heartbeat=new Timer(_=>{try{File.WriteAllText(Path.Combine(scratch.DirectoryPath,"heartbeat"),DateTime.UtcNow.ToString("O"));}catch(IOException){}},null,TimeSpan.Zero,TimeSpan.FromSeconds(10));
        }
        await WaitFile(Path.Combine(scratch.DirectoryPath,"ready.json"),TimeSpan.FromSeconds(60),token).ConfigureAwait(false);
        using(var ready=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(scratch.DirectoryPath,"ready.json"),token).ConfigureAwait(false)))
            if(!ready.RootElement.GetProperty("splashSuppressed").GetBoolean())throw new IOException("Blender's welcome screen was not suppressed.");
        lock(lifecycle)
        {
            token.ThrowIfCancellationRequested();ObjectDisposedException.ThrowIf(disposed,this);
            worker.Refresh();WindowHandle=worker.MainWindowHandle;
            if(WindowHandle==IntPtr.Zero)throw new IOException("Blender did not create a viewport window.");
            ShowWindow(WindowHandle,0);
        }
    }
    public async Task<string> NavigateAsync(double orbitX,double orbitY,double panX,double panY,double zoom)
    {
        await serial.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(!IsOpen)throw new IOException("Start the Blender session before changing the view.");
            double Bounded(double value,double limit)=>double.IsFinite(value)?Math.Clamp(value,-limit,limit):throw new ArgumentException("Invalid viewport movement.");
            return await RequestAsync(new{kind="navigate",orbitX=Bounded(orbitX,4),orbitY=Bounded(orbitY,4),panX=Bounded(panX,4),panY=Bounded(panY,4),zoom=Bounded(zoom,4)},_=>{}).ConfigureAwait(false);
        }
        catch(Exception ex)when(ex is IOException or TimeoutException){if(!disposed)Stop();throw;}
        finally{serial.Release();}
    }
    public async Task<JsonElement> ReadUvsAsync(string blender,string gameRoot,string asset,string texture,bool excludeSkin=true,bool excludeCut=true)
    {
        await serial.WaitAsync().ConfigureAwait(false);try{ObjectDisposedException.ThrowIf(disposed,this);await EnsureStartedAsync(blender).ConfigureAwait(false);return await RequestJsonAsync(new{kind="uv",gameRoot,asset,texture,excludeSkin,excludeCut}).ConfigureAwait(false);}finally{serial.Release();}
    }
    private async Task<string> RequestAsync(object command,Action<string[]> warnings)
    {
        var result=await RequestJsonAsync(command).ConfigureAwait(false);
        warnings(result.GetProperty("warnings").EnumerateArray().Select(w=>w.GetString()!).ToArray());
        var image=result.GetProperty("image").GetString();if(string.IsNullOrEmpty(image))return "";
        var relative=Path.GetFileName(image);var data=BlenderScratch.ReadImage(scratch.DirectoryPath,relative);File.Delete(Path.Combine(scratch.DirectoryPath,relative));return data;
    }
    private async Task<JsonElement> RequestJsonAsync(object command)
    {
        CancellationToken token;lock(lifecycle){ObjectDisposedException.ThrowIf(disposed,this);token=lifetime.Token;}
        var id=Guid.NewGuid().ToString("N");var request=Path.Combine(scratch.DirectoryPath,"request-"+id+".json");
        var values=JsonSerializer.SerializeToElement(command).EnumerateObject().ToDictionary(p=>p.Name,p=>(object)p.Value);values["id"]=id;
        var temp=request+".tmp";await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(values),token).ConfigureAwait(false);lock(lifecycle){token.ThrowIfCancellationRequested();File.Move(temp,request);}
        var response=Path.Combine(scratch.DirectoryPath,"response-"+id+".json");await WaitFile(response,TimeSpan.FromMinutes(2),token).ConfigureAwait(false);
        using var result=JsonDocument.Parse(await File.ReadAllTextAsync(response,token).ConfigureAwait(false));File.Delete(response);
        if(!result.RootElement.GetProperty("ok").GetBoolean())throw new InvalidOperationException(result.RootElement.GetProperty("error").GetString());
        lock(lifecycle){token.ThrowIfCancellationRequested();if(result.RootElement.TryGetProperty("generation",out var generation))LastSceneGeneration=generation.GetInt64();if(result.RootElement.TryGetProperty("hasGeometry",out var geometry))HasVisibleGeometry=geometry.GetBoolean();}
        return result.RootElement.Clone();
    }
    private async Task WaitFile(string path,TimeSpan timeout,CancellationToken token)
    {
        var clock=Stopwatch.StartNew();
        while(!File.Exists(path))
        {token.ThrowIfCancellationRequested();ObjectDisposedException.ThrowIf(disposed,this);if(!IsOpen)throw new IOException("The Blender preview window was closed.");if(clock.Elapsed>timeout)throw new TimeoutException("Blender preview did not respond in time.");await Task.Delay(50,token).ConfigureAwait(false);}
    }
    public void Stop(){lock(lifecycle){if(!disposed)StopLocked();}}
    private void StopLocked()
    {
        lifetime.Cancel();lifetime.Dispose();lifetime=new CancellationTokenSource();
        heartbeat?.Dispose();heartbeat=null;
        try{if(process is {HasExited:false}){process.Kill(true);process.WaitForExit(2000);}}catch(InvalidOperationException){}
        process?.Dispose();process=null;WindowHandle=IntPtr.Zero;HasVisibleGeometry=false;LastSceneGeneration=0;Frames.ResetFrame();
        if(Directory.Exists(scratch.DirectoryPath))foreach(var file in Directory.EnumerateFiles(scratch.DirectoryPath))if(Path.GetFileName(file)!=".mist-blender-session")try{File.Delete(file);}catch(IOException){}
    }
    public void Dispose(){lock(lifecycle){if(disposed)return;disposed=true;StopLocked();lifetime.Dispose();Frames.Dispose();scratch.Dispose();}}
}
