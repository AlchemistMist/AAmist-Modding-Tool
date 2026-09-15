// Author: AAmistAI

namespace MistTests.Helpers;

/// <summary>
/// Synchronous IProgress implementation for tests. The BCL Progress&lt;T&gt;
/// posts callbacks to the captured SynchronizationContext or thread pool,
/// so assertions can run before the callback fires - a flaky-test race.
/// This invokes the handler inline on the reporting thread instead.
/// </summary>
public sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    public SyncProgress(Action<T> handler) => _handler = handler;

    public void Report(T value) => _handler(value);
}
