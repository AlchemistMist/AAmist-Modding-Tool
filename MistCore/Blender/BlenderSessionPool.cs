// Author: AAmistAI
namespace MistCore.Blender;

/// <summary>
/// A module-owned group of Blender sessions. Keeps one idle session warm and
/// leases independent sessions to simultaneous views. Never reuses an attached view.
/// </summary>
public sealed class BlenderSessionPool : IDisposable
{
    private readonly object gate=new();
    private readonly HashSet<NativeBlenderSession> sessions=[];
    private NativeBlenderSession? idle;
    private bool disposed;
    public async Task WarmAsync(string executable)
    {
        NativeBlenderSession session;
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            session=idle??=Create();
        }
        await session.StartAsync(executable).ConfigureAwait(false);
    }
    public BlenderSessionLease Acquire()
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            var session=idle??Create();idle=null;
            return new BlenderSessionLease(this,session);
        }
    }
    private NativeBlenderSession Create()
    {
        var session=new NativeBlenderSession();sessions.Add(session);return session;
    }
    internal void Return(NativeBlenderSession session)
    {
        lock(gate)
        {
            if(!disposed&&idle==null){idle=session;return;}
            sessions.Remove(session);
        }
        session.Dispose();
    }
    public void Dispose()
    {
        NativeBlenderSession[] owned;
        lock(gate)
        {
            if(disposed)return;disposed=true;owned=sessions.ToArray();sessions.Clear();idle=null;
        }
        foreach(var session in owned)session.Dispose();
    }
}

public sealed class BlenderSessionLease : IDisposable
{
    private BlenderSessionPool? pool;
    public NativeBlenderSession Session {get;}
    internal BlenderSessionLease(BlenderSessionPool pool,NativeBlenderSession session){this.pool=pool;Session=session;}
    /// <summary>The caller must dispose its frame surface before releasing this lease.</summary>
    public void Dispose()=>Interlocked.Exchange(ref pool,null)?.Return(Session);
}
