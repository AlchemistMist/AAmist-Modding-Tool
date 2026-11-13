// Author: AAmistAI
using System.IO.MemoryMappedFiles;
using MistCore.Blender;
namespace MistTests;
public sealed class BlenderFrameChannelTests
{
    [Fact]
    public void PublishesOnlyCompletedFramesAndKeepsTheLastFrameDuringImport()
    {
        using var channel=new BlenderFrameChannel();
        using var peer=MemoryMappedFile.OpenExisting(channel.Name);
        using var view=peer.CreateViewAccessor();
        Assert.Null(channel.ReadLatest(0));
        view.Write(16,1L);view.Write(4,2);view.Write(8,1);view.Write(24,7L);
        view.WriteArray(BlenderFrameChannel.PixelOffset,new byte[]{1,2,3,255,4,5,6,255},0,8);
        Assert.Null(channel.ReadLatest(0));
        view.Write(16,2L);
        var frame=Assert.IsType<BlenderRawFrame>(channel.ReadLatest(0));
        Assert.Equal(7,frame.Generation);Assert.Equal(2,frame.Width);
        Assert.Equal(new byte[]{1,2,3,255,4,5,6,255},frame.Pixels);
        Assert.Null(channel.ReadLatest(frame.Sequence));
        view.Write(16,3L);Assert.Null(channel.ReadLatest(frame.Sequence));
        Assert.Equal(255,frame.Pixels[7]);
        view.Write(4,BlenderFrameChannel.MaximumSize+1);view.Write(16,4L);
        Assert.Null(channel.ReadLatest(frame.Sequence));
    }
    [Fact]
    public void CameraControlsAreCumulativeBoundedAndIgnoreDisabledInput()
    {
        using var channel=new BlenderFrameChannel();using var peer=MemoryMappedFile.OpenExisting(channel.Name);using var view=peer.CreateViewAccessor();
        channel.Move(1,2,3,4,5);Assert.Equal(0,view.ReadDouble(152));
        channel.Configure(2560,1280,true);
        Assert.Equal(1280,view.ReadInt32(136));Assert.Equal(640,view.ReadInt32(140));
        channel.Move(.1,.2,.3,.4,.5);channel.Move(.1,.2,.3,.4,.5);channel.Move(double.NaN,0,0,0,0);
        Assert.Equal(.2,view.ReadDouble(152));Assert.Equal(1,view.ReadDouble(184));Assert.Equal(0,view.ReadInt64(128)%2);
        channel.Configure(640,800,false);channel.Move(1,1,1,1,1);Assert.Equal(.2,view.ReadDouble(152));
    }
    [Fact]
    public async Task FrameWaitUsesPublishedGenerationAndSupportsTimeoutAndRestart()
    {
        using var channel=new BlenderFrameChannel();using var peer=MemoryMappedFile.OpenExisting(channel.Name);using var view=peer.CreateViewAccessor();
        view.Write(24,5L);view.Write(16,1L);
        await Assert.ThrowsAsync<TimeoutException>(()=>channel.WaitForGenerationAsync(5,TimeSpan.FromMilliseconds(25)));
        view.Write(16,2L);await channel.WaitForGenerationAsync(5,TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<IOException>(()=>channel.WaitForGenerationAsync(6,TimeSpan.FromSeconds(1),workerAlive:()=>false));
        var epoch=channel.Epoch;channel.ResetFrame();Assert.NotEqual(epoch,channel.Epoch);Assert.Equal(0,view.ReadInt64(16));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>channel.WaitForGenerationAsync(6,TimeSpan.FromSeconds(1),cancel.Token));
    }
    [Fact]
    public void MapIsReleasedOnDispose()
    {
        var channel=new BlenderFrameChannel();var name=channel.Name;channel.Dispose();channel.Dispose();
        Assert.Throws<FileNotFoundException>(()=>MemoryMappedFile.OpenExisting(name));
        Assert.Null(channel.ReadLatest(0));
    }
}
