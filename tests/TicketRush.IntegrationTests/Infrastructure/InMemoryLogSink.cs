using System.Collections.Concurrent;

using Serilog.Core;
using Serilog.Events;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Captures every log event the Api writes (registered in DI; the Api's Serilog setup picks it up with
/// ReadFrom.Services). The request-completion line can be written just after the client already has the
/// response, so tests wait for it with <see cref="WaitForAsync"/> instead of sleeping.
/// </summary>
public sealed class InMemoryLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();
    private readonly Lock _gate = new();
    private readonly List<(Func<LogEvent, bool> Predicate, TaskCompletionSource<LogEvent> Signal)> _waiters = [];

    public IReadOnlyList<LogEvent> Events => [.. _events];

    public void Emit(LogEvent logEvent)
    {
        _events.Enqueue(logEvent);

        lock (_gate)
        {
            foreach (var waiter in _waiters.Where(w => w.Predicate(logEvent)).ToArray())
            {
                waiter.Signal.TrySetResult(logEvent);
                _waiters.Remove(waiter);
            }
        }
    }

    public void Clear() => _events.Clear();

    /// <summary>Completes when a matching event has been (or is later) written. Times out after 10 seconds.</summary>
    public async Task<LogEvent> WaitForAsync(Func<LogEvent, bool> predicate, CancellationToken cancellationToken)
    {
        TaskCompletionSource<LogEvent> signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_gate)
        {
            if (_events.FirstOrDefault(predicate) is { } existing)
            {
                return existing;
            }

            _waiters.Add((predicate, signal));
        }

        return await signal.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
    }
}
