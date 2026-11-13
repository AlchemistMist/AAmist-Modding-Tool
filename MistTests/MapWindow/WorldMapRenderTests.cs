// Author: AAmistAI
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistTests.Data;
using MistUi.MapViewport;

namespace MistTests.MapWindow;

public sealed class WorldMapRenderTests
{
    [Fact]
    public void Rendering_ClipsNorthUpSectorsAndHonorsLayerVisibilityAndOpacity()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), "MistWorldRender_" + Guid.NewGuid() + ".dds");
            try
            {
                File.WriteAllBytes(path, DdsTests.MakeDds(mips: false));
                using var viewport = new WorldMapViewport { ShowGrid = false };
                viewport.Resources["Theme.BackgroundDeep"] = new object();
                var layer = new WorldMapLayer("Zone maps", [new("test", path, new(0, 0, 128, 128), [new(0, 0, 128, 64)])]);
                viewport.SetScene(new(new(0, 0, 128, 128), 64, [layer]));
                viewport.Measure(new(128, 128)); viewport.Arrange(new(0, 0, 128, 128));
                Render(viewport);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (viewport.PendingTextureCount != 0)
                {
                    if (DateTime.UtcNow > deadline) throw new Exception("Test texture timed out.");
                    var frame = new DispatcherFrame();
                    Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                    Dispatcher.PushFrame(frame);
                    Thread.Sleep(5);
                }
                Assert.Empty(viewport.TextureErrors);
                var full = Render(viewport);
                Assert.Equal(0, Alpha(full, 32, 32));
                Assert.Equal(255, Alpha(full, 32, 96));
                layer.Opacity = 0.5; viewport.RefreshLayers();
                Assert.InRange(Alpha(Render(viewport), 32, 96), 127, 128);
                layer.IsVisible = false; viewport.RefreshLayers();
                Assert.Equal(0, Alpha(Render(viewport), 32, 96));
                layer.IsVisible = true; layer.Opacity = 1; viewport.RefreshLayers();
                viewport.ZoomAt(2, new Point(64, 64));
                Assert.Equal(new Point(64, 64), viewport.ViewToWorld(new(64, 64)));
                Assert.Equal(255, Alpha(Render(viewport), 32, 96));
            }
            catch (Exception ex) { error = ex; }
            finally { File.Delete(path); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static BitmapSource Render(WorldMapViewport viewport)
    {
        viewport.UpdateLayout();
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        var bitmap = new RenderTargetBitmap(128, 128, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(viewport);
        return bitmap;
    }
    private static byte Alpha(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4]; bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[3];
    }
}
