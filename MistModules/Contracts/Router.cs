namespace MistModules.Contracts;

/// <summary>
/// In-process message router for decoupled module-to-module and module-to-shell communication.
/// Supports fire-and-forget broadcast via <see cref="Send{T}"/> and single-handler
/// request-response via <see cref="RequestAsync{TReq, TRes}"/>.
/// Messages are plain records or classes defined by callers - no base class required.
/// Thread-safe: all dictionary access is guarded by a lock.
/// </summary>
public class Router
{
    private readonly object _lock = new();
    private readonly Dictionary<Type, List<Delegate>> _fireAndForget = new();
    private readonly Dictionary<(Type, Type), Delegate> _requestResponse = new();

    /// <summary>
    /// Subscribe a fire-and-forget handler for messages of type <typeparamref name="T"/>.
    /// Multiple handlers per message type are allowed - all are invoked by <see cref="Send{T}"/>.
    /// </summary>
    public void Handle<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_lock)
        {
            if (!_fireAndForget.TryGetValue(typeof(T), out var list))
            {
                list = new List<Delegate>();
                _fireAndForget[typeof(T)] = list;
            }

            list.Add(handler);
        }
    }

    /// <summary>
    /// Subscribe a request-response handler for the
    /// (<typeparamref name="TReq"/>, <typeparamref name="TRes"/>) pair.
    /// Only one handler per pair is active at a time. If a handler is already registered
    /// for this pair, the new one replaces it (last-wins policy).
    /// </summary>
    public void Handle<TReq, TRes>(Func<TReq, Task<TRes>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_lock)
        {
            _requestResponse[(typeof(TReq), typeof(TRes))] = handler;
        }
    }

    /// <summary>
    /// Dispatch a fire-and-forget message to all registered handlers for type <typeparamref name="T"/>.
    /// If no handlers are registered, this is a silent no-op.
    /// Handlers are invoked on the caller's thread. If a handler throws, the exception
    /// propagates and remaining handlers for this dispatch will not run.
    /// </summary>
    public void Send<T>(T message)
    {
        List<Delegate> snapshot;

        lock (_lock)
        {
            if (!_fireAndForget.TryGetValue(typeof(T), out var list) || list.Count == 0)
                return;

            snapshot = new List<Delegate>(list);
        }

        foreach (var handler in snapshot)
        {
            ((Action<T>)handler)(message);
        }
    }

    /// <summary>
    /// Dispatch a request to the registered handler for the
    /// (<typeparamref name="TReq"/>, <typeparamref name="TRes"/>) pair and return its response.
    /// Throws <see cref="InvalidOperationException"/> if no handler is registered.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// No handler registered for the given request/response type pair.
    /// </exception>
    public Task<TRes> RequestAsync<TReq, TRes>(TReq request)
    {
        Delegate handler;

        lock (_lock)
        {
            if (!_requestResponse.TryGetValue((typeof(TReq), typeof(TRes)), out handler!))
            {
                throw new InvalidOperationException(
                    $"No request handler registered for request type {typeof(TReq).Name} "
                    + $"(response type {typeof(TRes).Name}).");
            }
        }

        return ((Func<TReq, Task<TRes>>)handler)(request);
    }
}
