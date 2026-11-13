// Author: AAmistAI
using System.Diagnostics;
using System.IO;
using System.Text.Json;
namespace MistCore.Blender;
public sealed record BlenderProgress(int Processed,int Total,int Rendered,int Reused,int Failed,int Warned=0)
{
    public static BlenderProgress? Parse(string line)
    {
        if(!line.StartsWith("MIST_PROGRESS ",StringComparison.Ordinal))return null;
        try
        {
            using var doc=JsonDocument.Parse(line[14..]);var p=doc.RootElement;
            return new(p.GetProperty("processed").GetInt32(),p.GetProperty("total").GetInt32(),p.GetProperty("rendered").GetInt32(),p.GetProperty("reused").GetInt32(),p.GetProperty("failed").GetInt32(),p.TryGetProperty("warned",out var warned)?warned.GetInt32():0);
        }catch(Exception ex)when(ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){return null;}
    }
}
public sealed class BlenderRenderJob
{
    private readonly object gate=new();
    private readonly List<BlenderRenderJob> children=[];
    private Process? process;
    private bool cancelled;
    public void Cancel()
    {
        BlenderRenderJob[] workers;
        lock(gate){cancelled=true;try{if(process is {HasExited:false})process.Kill(true);}catch(InvalidOperationException){}workers=children.ToArray();}
        foreach(var worker in workers)worker.Cancel();
    }
    public async Task RunAsync(string blender,string input,string output,IProgress<BlenderProgress> progress,int workers=1)
    {
        if(workers<1||workers>8)throw new ArgumentOutOfRangeException(nameof(workers));
        if(workers>1){await RunParallelAsync(blender,input,output,progress,workers).ConfigureAwait(false);return;}
        await RunSingleAsync(blender,input,output,progress,Math.Max(1,Environment.ProcessorCount-2)).ConfigureAwait(false);
    }
    private async Task RunSingleAsync(string blender,string input,string output,IProgress<BlenderProgress> progress,int threads)
    {
        var start=new ProcessStartInfo(blender){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"--background","--threads",threads.ToString(System.Globalization.CultureInfo.InvariantCulture),"--python-exit-code","1","--python",BlenderRuntime.ScriptPath("render_thumbnails.py"),"--",input})start.ArgumentList.Add(arg);
        start.Environment["OMP_NUM_THREADS"]=threads.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["OPENBLAS_NUM_THREADS"]="1";
        start.Environment["MKL_NUM_THREADS"]="1";
        start.Environment["MIST_RENDER_THREADS"]=threads.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Process started;
        lock(gate){if(cancelled)throw new OperationCanceledException("Rendering cancelled.");started=Process.Start(start)??throw new IOException("Could not start Blender.");process=started;}
        using var running=started;
        try{running.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(Exception ex)when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}
        var last=new BlenderProgress(0,0,0,0,0);var clock=Stopwatch.StartNew();
        var logPath=Path.Combine(output,"blender-thumbnail.log");
        using var log=new StreamWriter(logPath,false);
        var errors=running.StandardError.ReadToEndAsync();
        try
        {
            while(await running.StandardOutput.ReadLineAsync().ConfigureAwait(false) is {} line)
            {
                await log.WriteLineAsync(line).ConfigureAwait(false);
                var parsed=BlenderProgress.Parse(line);if(parsed==null)continue;last=parsed;
                if(clock.ElapsedMilliseconds>=100 || parsed.Processed==0 || parsed.Processed==parsed.Total){progress.Report(parsed);clock.Restart();}
            }
            await running.WaitForExitAsync().ConfigureAwait(false);
            await log.WriteLineAsync(await errors.ConfigureAwait(false)).ConfigureAwait(false);
            progress.Report(last);
            if(cancelled)throw new OperationCanceledException("Rendering cancelled.");
            if(running.ExitCode!=0)throw new IOException("Blender did not finish. See "+logPath);
        }
        finally{lock(gate)process=null;}
    }
    private sealed class ProgressRelay(Action<BlenderProgress> action):IProgress<BlenderProgress>
    {public void Report(BlenderProgress value)=>action(value);}
    private async Task RunParallelAsync(string blender,string input,string output,IProgress<BlenderProgress> progress,int count)
    {
        var plans=await Task.Run(()=>BlenderWorkerPlanner.Create(input,output,count)).ConfigureAwait(false);
        var totals=plans.Select(p=>new BlenderProgress(0,p.Count,0,0,0)).ToArray();
        var progressGate=new object();var reportClock=Stopwatch.StartNew();
        BlenderProgress Combined()=>new(totals.Sum(p=>p.Processed),totals.Sum(p=>p.Total),totals.Sum(p=>p.Rendered),totals.Sum(p=>p.Reused),totals.Sum(p=>p.Failed),totals.Sum(p=>p.Warned));
        var workers=plans.Select(_=>new BlenderRenderJob()).ToArray();
        lock(gate){if(cancelled)throw new OperationCanceledException("Rendering cancelled.");children.AddRange(workers);}
        progress.Report(Combined());
        var threads=Math.Max(1,(Environment.ProcessorCount-2)/Math.Max(1,workers.Length));
        async Task RunWorker(int index)
        {
            try
            {
                await workers[index].RunSingleAsync(blender,plans[index].Input,plans[index].Directory,new ProgressRelay(p=>
                {lock(progressGate){totals[index]=p;if(reportClock.ElapsedMilliseconds>=150||totals.All(t=>t.Processed>=t.Total)){progress.Report(Combined());reportClock.Restart();}}}),threads).ConfigureAwait(false);
            }
            catch{foreach(var worker in workers)worker.Cancel();throw;}
        }
        Exception? failure=null;
        try{await Task.WhenAll(Enumerable.Range(0,workers.Length).Select(RunWorker)).ConfigureAwait(false);}
        catch(Exception ex){failure=ex;}
        try
        {
            // Only the coordinator publishes the shared manifest, after every
            // worker has stopped. This also preserves cancellation checkpoints.
            await Task.Run(()=>BlenderWorkerPlanner.Merge(output,plans)).ConfigureAwait(false);
            var final=Combined();progress.Report(final);
            var summary=$"Thumbnail scan {(failure==null?"complete":"stopped")}: {final.Processed} / {final.Total} processed, {final.Rendered} rendered, {final.Reused} reused, {final.Failed} failed, {final.Warned} with warnings. {workers.Length} Blender workers.";
            await File.WriteAllTextAsync(Path.Combine(output,"thumbnail-summary.txt"),summary).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(output,"blender-thumbnail.log"),summary+Environment.NewLine+string.Join(Environment.NewLine,plans.Select(p=>Path.Combine(p.Directory,"blender-thumbnail.log")))).ConfigureAwait(false);
            if(cancelled)throw new OperationCanceledException("Rendering cancelled. Completed worker checkpoints were kept.");
            if(failure!=null)throw new IOException("Blender worker stopped. Completed checkpoints were kept. See "+Path.Combine(output,"blender-thumbnail.log"),failure);
        }
        finally{lock(gate)children.Clear();}
    }
}
