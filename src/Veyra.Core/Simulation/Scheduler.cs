using System;
using System.Collections.Generic;
using Veyra.Core.Primitives;

namespace Veyra.Core.Simulation;

/// <summary>
/// Deterministic discrete-event queue (simulation engine design section 2.2). Items run in
/// <see cref="ScheduleKey"/> order; the sequence counter makes ties reproducible.
/// </summary>
/// <typeparam name="TItem">The kind of work held in the queue.</typeparam>
public sealed class Scheduler<TItem>
{
    private readonly PriorityQueue<TItem, ScheduleKey> _queue = new();
    private long _nextSequence;
    private SimInstant _lastDequeued = SimInstant.MinValue;

    /// <summary>Gets the number of queued items.</summary>
    public int Count => _queue.Count;

    /// <summary>Gets the time of the next item, or <see langword="null"/> when the queue is empty.</summary>
    public SimInstant? NextTime => _queue.TryPeek(out _, out ScheduleKey key) ? key.Time : null;

    /// <summary>Queues <paramref name="item"/> at <paramref name="time"/>.</summary>
    /// <param name="time">When the item runs. It must not precede the last item already dequeued.</param>
    /// <param name="item">The work.</param>
    /// <returns>The key assigned to the item.</returns>
    /// <exception cref="InvalidOperationException">Thrown when scheduling into the past.</exception>
    public ScheduleKey Schedule(SimInstant time, TItem item)
    {
        if (time < _lastDequeued)
        {
            throw new InvalidOperationException(
                $"Cannot schedule at {time} because the scheduler has already advanced to {_lastDequeued}.");
        }

        var key = new ScheduleKey(time, _nextSequence++);
        _queue.Enqueue(item, key);
        return key;
    }

    /// <summary>Removes and returns the earliest item.</summary>
    /// <param name="key">Receives the item's key.</param>
    /// <param name="item">Receives the item.</param>
    /// <returns><see langword="false"/> when the queue is empty.</returns>
    public bool TryDequeue(out ScheduleKey key, out TItem item)
    {
        if (_queue.TryDequeue(out TItem? dequeued, out key))
        {
            item = dequeued;
            _lastDequeued = key.Time;
            return true;
        }

        item = default!;
        return false;
    }
}
