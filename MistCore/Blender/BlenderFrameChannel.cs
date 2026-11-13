// Author: AAmistAI
using System.IO.MemoryMappedFiles;
namespace MistCore.Blender;

public sealed record BlenderRawFrame(long Sequence,long Generation,int Width,int Height,byte[] Pixels,double RenderMilliseconds);

/// <summary>Bounded latest-frame surface and cumulative camera input. No disk-backed pixels or UI-thread waits.</summary>
public sealed class BlenderFrameChannel : IDisposable
{
    public const int MaximumSize=1280,PixelOffset=4096,Capacity=PixelOffset+MaximumSize*MaximumSize*4;
    public string Name {get;}="Local\\MistBlenderFrames-"+Guid.NewGuid().ToString("N");
    private readonly MemoryMappedFile mapping;
    private readonly MemoryMappedViewAccessor view;
    private readonly object gate=new();
    private byte[] pixels=[];
    private long controlSequence;
    private int epoch;public int Epoch=>Volatile.Read(ref epoch);
    private double orbitX,orbitY,panX,panY,zoom;
    private int width=640,height=800;private bool enabled,disposed;
    public BlenderFrameChannel()
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Blender's shared frame surface requires Windows.");
        mapping=MemoryMappedFile.CreateNew(Name,Capacity);view=mapping.CreateViewAccessor();PublishControl();
    }
    public void Configure(int width,int height,bool enabled)
    {
        lock(gate){if(disposed)return;var factor=Math.Min(1.0,MaximumSize/(double)Math.Max(64,Math.Max(width,height)));this.width=Math.Clamp((int)(width*factor),64,MaximumSize);this.height=Math.Clamp((int)(height*factor),64,MaximumSize);this.enabled=enabled;PublishControl();}
    }
    public void Move(double orbitX,double orbitY,double panX,double panY,double zoom)
    {
        if(new[]{orbitX,orbitY,panX,panY,zoom}.Any(v=>!double.IsFinite(v)))return;
        lock(gate){if(disposed||!enabled)return;this.orbitX+=orbitX;this.orbitY+=orbitY;this.panX+=panX;this.panY+=panY;this.zoom+=zoom;PublishControl();}
    }
    private void PublishControl()
    {
        view.Write(128,++controlSequence);Thread.MemoryBarrier();
        view.Write(136,width);view.Write(140,height);view.Write(144,enabled?1:0);
        view.Write(152,orbitX);view.Write(160,orbitY);view.Write(168,panX);view.Write(176,panY);view.Write(184,zoom);
        Thread.MemoryBarrier();view.Write(128,++controlSequence);
    }
    public BlenderRawFrame? ReadLatest(long previousSequence)
    {
        lock(gate)
        {
            if(disposed)return null;
            var sequence=view.ReadInt64(16);if(sequence==0||sequence==previousSequence||(sequence&1)!=0)return null;
            Thread.MemoryBarrier();var w=view.ReadInt32(4);var h=view.ReadInt32(8);
            if(w<1||h<1||w>MaximumSize||h>MaximumSize)return null;
            var length=checked(w*h*4);if(pixels.Length!=length)pixels=new byte[length];
            var generation=view.ReadInt64(24);var milliseconds=view.ReadDouble(40);
            view.ReadArray(PixelOffset,pixels,0,length);Thread.MemoryBarrier();
            if(view.ReadInt64(16)!=sequence)return null;
            return new(sequence,generation,w,h,pixels,milliseconds);
        }
    }
    public async Task WaitForGenerationAsync(long generation,TimeSpan timeout,CancellationToken cancellationToken=default,Func<bool>? workerAlive=null)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if(workerAlive!=null&&!workerAlive())throw new IOException("The Blender preview worker stopped before presenting a frame.");
            lock(gate)
            {
                ObjectDisposedException.ThrowIf(disposed,this);
                var seq=view.ReadInt64(16);Thread.MemoryBarrier();var current=view.ReadInt64(24);Thread.MemoryBarrier();
                if(seq>0&&(seq&1)==0&&current>=generation&&seq==view.ReadInt64(16))return;
            }
            if(clock.Elapsed>timeout)throw new TimeoutException("Blender imported the scene but did not present a viewport frame.");
            await Task.Delay(15,cancellationToken).ConfigureAwait(false);
        }
    }
    public void ResetFrame(){lock(gate){if(!disposed){view.Write(16,0L);view.Write(24,0L);Interlocked.Increment(ref epoch);}}}
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;view.Dispose();mapping.Dispose();pixels=[];}}
}
