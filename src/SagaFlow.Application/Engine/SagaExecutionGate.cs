using System.Collections.Concurrent;

namespace SagaFlow.Application.Engine;

/// <summary>
/// Serializes in-process execution of a single saga so the HTTP request path and
/// the background worker cannot mutate the same instance concurrently.
/// </summary>
public sealed class SagaExecutionGate
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();

    public async Task<IAsyncDisposable> AcquireAsync(Guid sagaId, CancellationToken cancellationToken)
    {
        var gate = _gates.GetOrAdd(sagaId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(gate);
    }

    private sealed class Releaser : IAsyncDisposable
    {
        private readonly SemaphoreSlim _gate;
        private int _disposed;

        public Releaser(SemaphoreSlim gate)
        {
            _gate = gate;
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _gate.Release();
            }

            return ValueTask.CompletedTask;
        }
    }
}
