using System;
using System.Collections.Generic;
using Veyra.Core.Primitives;

namespace Veyra.Core.Simulation;

/// <summary>A record that has left a sink buffer with its final sequence number.</summary>
/// <typeparam name="TRecord">The record type.</typeparam>
/// <param name="Id">The record identifier: sink ordinal and per-sink sequence.</param>
/// <param name="WriteTime">The instant at which the sink wrote the record.</param>
/// <param name="Record">The record.</param>
public readonly record struct SequencedRecord<TRecord>(RecordId Id, SimInstant WriteTime, TRecord Record);

/// <summary>
/// Per-sink min-heap ordered by <c>(WriteTime, EmitSequence)</c> (simulation engine design section 8).
/// Records leave in final order once the watermark passes their write time, and receive
/// consecutive <c>SinkSequence</c> numbers at that point.
/// </summary>
/// <typeparam name="TRecord">The record type.</typeparam>
public sealed class SinkBuffer<TRecord>
{
    private readonly PriorityQueue<TRecord, (SimInstant WriteTime, long EmitSequence)> _heap = new();
    private readonly SinkId _sink;
    private long _nextEmitSequence;
    private long _nextSinkSequence;
    private SimInstant _watermark = SimInstant.MinValue;

    /// <summary>Initializes a buffer for <paramref name="sink"/>.</summary>
    /// <param name="sink">The sink ordinal.</param>
    /// <param name="initialSequence">The sequence of the first record, for example derived from host age.</param>
    public SinkBuffer(SinkId sink, long initialSequence = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialSequence);
        _sink = sink;
        _nextSinkSequence = initialSequence;
    }

    /// <summary>Gets the number of records waiting for the watermark.</summary>
    public int Pending => _heap.Count;

    /// <summary>Gets the sink this buffer belongs to.</summary>
    public SinkId Sink => _sink;

    /// <summary>Gets the earliest write time among pending records, or <see langword="null"/> when empty.</summary>
    public SimInstant? EarliestWriteTime => _heap.TryPeek(out _, out (SimInstant WriteTime, long EmitSequence) key) ? key.WriteTime : null;

    /// <summary>Gets the sequence the next flushed record receives.</summary>
    public long NextSequence => _nextSinkSequence;

    /// <summary>Buffers <paramref name="record"/> for writing at <paramref name="writeTime"/>.</summary>
    /// <param name="writeTime">When the sink writes the record. It must not precede the watermark.</param>
    /// <param name="record">The record.</param>
    /// <exception cref="InvalidOperationException">Thrown when the write time is already behind the watermark.</exception>
    public void Write(SimInstant writeTime, TRecord record)
    {
        if (writeTime < _watermark)
        {
            throw new InvalidOperationException(
                $"Write time {writeTime} precedes the sink watermark {_watermark}; the emitted order would not be final.");
        }

        _heap.Enqueue(record, (writeTime, _nextEmitSequence++));
    }

    /// <summary>Flushes every record whose write time is at or before <paramref name="now"/>.</summary>
    /// <param name="now">The new watermark. It must not move backwards.</param>
    /// <param name="emit">Receives records in final order.</param>
    public void AdvanceWatermark(SimInstant now, Action<SequencedRecord<TRecord>> emit)
    {
        ArgumentNullException.ThrowIfNull(emit);
        if (now < _watermark)
        {
            throw new InvalidOperationException($"Watermark cannot move backwards from {_watermark} to {now}.");
        }

        _watermark = now;
        while (_heap.TryPeek(out _, out (SimInstant WriteTime, long EmitSequence) key) && key.WriteTime <= now)
        {
            _heap.TryDequeue(out TRecord? record, out key);
            emit(new SequencedRecord<TRecord>(RecordId.Create(_sink, _nextSinkSequence++), key.WriteTime, record!));
        }
    }

    /// <summary>Flushes everything that remains, in final order.</summary>
    /// <param name="emit">Receives records in final order.</param>
    public void FlushAll(Action<SequencedRecord<TRecord>> emit)
    {
        ArgumentNullException.ThrowIfNull(emit);
        while (_heap.TryDequeue(out TRecord? record, out (SimInstant WriteTime, long EmitSequence) key))
        {
            emit(new SequencedRecord<TRecord>(RecordId.Create(_sink, _nextSinkSequence++), key.WriteTime, record!));
        }
    }
}
