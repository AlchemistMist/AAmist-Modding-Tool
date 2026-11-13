// Author: AAmistAI
using System.Runtime.InteropServices;
using System.Windows;
namespace MistUi.Blender;

/// <summary>Expose a WPF viewport surface through the sibling browser HWND airspace.</summary>
public static class NativeViewportOcclusion
{
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr target,IntPtr first,IntPtr second,int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr region);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window,out NativeRect rect);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect {public int Left,Top,Right,Bottom;}
    public static void ClipBrowser(IntPtr browser,Rect? viewport)
    {
        if(browser==IntPtr.Zero)return;
        if(viewport==null){SetWindowRgn(browser,IntPtr.Zero,true);return;}
        if(!GetClientRect(browser,out var bounds))return;
        var r=viewport.Value;
        var full=CreateRectRgn(0,0,bounds.Right,bounds.Bottom);
        var hole=CreateRectRgn((int)Math.Floor(r.Left),(int)Math.Floor(r.Top),(int)Math.Ceiling(r.Right),(int)Math.Ceiling(r.Bottom));
        try
        {
            CombineRgn(full,full,hole,4); // RGN_DIFF
            if(SetWindowRgn(browser,full,true)!=0)full=IntPtr.Zero; // Windows owns it after success.
        }
        finally{DeleteObject(hole);if(full!=IntPtr.Zero)DeleteObject(full);}
    }
}
