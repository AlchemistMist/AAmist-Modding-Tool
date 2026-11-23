// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Blender;
namespace MistUi.Blender;

/// <summary>A normal WPF image surface. Never parents, owns, or sends window messages to Blender.</summary>
public sealed class BlenderFrameView : UserControl,IDisposable
{
    private readonly Image image=new(){Stretch=Stretch.Uniform};
    private BlenderFrameChannel? channel;
    private WriteableBitmap? bitmap;
    private long sequence;private bool dragging,pan,disposed,preparing,rightDragMoved;private int epoch;private Point last,dragStart;
    private MouseButton dragButton;
    public long FramesPresented{get;private set;}
    public double LastRenderMilliseconds{get;private set;}
    public long PresentedGeneration{get;private set;}
    public bool IsAttached=>channel!=null;
    public BlenderFrameView()
    {
        var root=new Grid();root.SetResourceReference(Panel.BackgroundProperty,"Theme.PanelBackground");root.Children.Add(image);Content=root;Focusable=true;
        Loaded+=(_,_)=>CompositionTarget.Rendering+=Present;
        Unloaded+=(_,_)=>CompositionTarget.Rendering-=Present;
        SizeChanged+=(_,_)=>Configure();IsVisibleChanged+=(_,_)=>Configure();
        PreviewMouseDown+=(_,e)=>{if(channel==null||dragging)return;Focus();dragButton=e.ChangedButton;pan=dragButton!=MouseButton.Left||Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);dragging=true;rightDragMoved=false;dragStart=last=e.GetPosition(this);CaptureMouse();e.Handled=true;};
        PreviewMouseMove+=(_,e)=>
        {
            if(!dragging)return;
            var point=e.GetPosition(this);
            e.Handled=true;
            if(dragButton==MouseButton.Right&&!rightDragMoved)
            {
                rightDragMoved=Math.Abs(point.X-dragStart.X)>=SystemParameters.MinimumHorizontalDragDistance||
                    Math.Abs(point.Y-dragStart.Y)>=SystemParameters.MinimumVerticalDragDistance;
                if(!rightDragMoved)return;
            }
            var dx=(point.X-last.X)/Math.Max(1,ActualWidth);var dy=(point.Y-last.Y)/Math.Max(1,ActualHeight);
            last=point;channel?.Move(pan?0:dx,pan?0:dy,pan?dx:0,pan?dy:0,0);
        };
        PreviewMouseUp+=(_,e)=>
        {
            if(!dragging||e.ChangedButton!=dragButton)return;
            e.Handled=dragButton!=MouseButton.Right||rightDragMoved;
            dragging=false;ReleaseMouseCapture();
        };
        LostMouseCapture+=(_,_)=>dragging=false;
        PreviewMouseWheel+=(_,e)=>{channel?.Move(0,0,0,0,-e.Delta*.001);e.Handled=true;};
        PreviewKeyDown+=(_,e)=>{var dx=e.Key==Key.Right?.035:e.Key==Key.Left?-.035:0;var dy=e.Key==Key.Down?.035:e.Key==Key.Up?-.035:0;var z=e.Key is Key.Add or Key.OemPlus?-.12:e.Key is Key.Subtract or Key.OemMinus?.12:0;if(dx==0&&dy==0&&z==0)return;var p=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);channel?.Move(p?0:dx,p?0:dy,p?dx:0,p?dy:0,z);e.Handled=true;};
    }
    public void Attach(BlenderFrameChannel? frames)
    {
        if(channel==frames)return;
        channel?.Configure(64,64,false);
        channel=frames;sequence=0;bitmap=null;image.Source=null;PresentedGeneration=0;Configure();
    }
    public void PrepareFrame(){preparing=true;Configure(true);}
    public void FinishFrame(){preparing=false;Configure();}
    private void Configure(bool? enabled=null)
    {
        if(disposed)return;
        var dpi=VisualTreeHelper.GetDpi(this);
        channel?.Configure((int)(Math.Max(64,Width>0?Width:ActualWidth)*dpi.DpiScaleX),(int)(Math.Max(64,Height>0?Height:ActualHeight)*dpi.DpiScaleY),enabled??(preparing||IsVisible));
    }
    private void Present(object? sender,EventArgs args)
    {
        if(disposed||!IsVisible||channel==null)return;
        if(epoch!=channel.Epoch){epoch=channel.Epoch;sequence=0;}
        var frame=channel.ReadLatest(sequence);if(frame==null)return;
        if(bitmap==null||bitmap.PixelWidth!=frame.Width||bitmap.PixelHeight!=frame.Height){bitmap=new WriteableBitmap(frame.Width,frame.Height,96,96,PixelFormats.Bgra32,null);image.Source=bitmap;}
        bitmap.WritePixels(new Int32Rect(0,0,frame.Width,frame.Height),frame.Pixels,frame.Width*4,0);
        sequence=frame.Sequence;PresentedGeneration=frame.Generation;LastRenderMilliseconds=frame.RenderMilliseconds;FramesPresented++;
    }
    public void Dispose(){if(disposed)return;disposed=true;CompositionTarget.Rendering-=Present;channel?.Configure(64,64,false);channel=null;image.Source=null;bitmap=null;}
}
