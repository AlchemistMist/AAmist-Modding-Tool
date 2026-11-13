// Author: AAmistAI
using MistCore.Blender;
using MistUi.Blender;
namespace MistTests;

public sealed class BlenderInfrastructureTests
{
    [Fact]
    public void SharedServicesAreUsableWithoutReferencingTheEquipmentModule()
    {
        Assert.Equal("MistCore",typeof(NativeBlenderSession).Assembly.GetName().Name);
        Assert.Equal("MistCore",typeof(BlenderRenderJob).Assembly.GetName().Name);
        Assert.Equal("MistUi",typeof(BlenderFrameView).Assembly.GetName().Name);
        Assert.False(typeof(System.Windows.Interop.HwndHost).IsAssignableFrom(typeof(BlenderFrameView)));
        Assert.True(File.Exists(BlenderRuntime.ScriptPath("native_asset_session.py")));
        Assert.True(File.Exists(BlenderRuntime.ScriptPath("render_thumbnails.py")));
        Assert.Throws<ArgumentException>(()=>BlenderRuntime.ScriptPath("../outside.py"));
    }
    [Fact]
    public void PoolReusesReturnedSessionsButNeverSharesAnActiveLease()
    {
        using var pool=new BlenderSessionPool();
        var first=pool.Acquire();var second=pool.Acquire();
        var retained=first.Session;var extra=second.Session;
        var retainedPath=Path.GetDirectoryName(retained.ViewportMetricsPath)!;
        var extraPath=Path.GetDirectoryName(extra.ViewportMetricsPath)!;
        Assert.NotSame(retained,extra);
        first.Dispose();first.Dispose();second.Dispose();
        Assert.False(Directory.Exists(extraPath));
        using var reused=pool.Acquire();Assert.Same(retained,reused.Session);
        pool.Dispose();Assert.False(Directory.Exists(retainedPath));
        Assert.Throws<ObjectDisposedException>(()=>pool.Acquire());
        reused.Dispose();
    }
}
