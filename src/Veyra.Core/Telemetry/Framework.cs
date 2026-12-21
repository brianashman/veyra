using System.Collections.Immutable;
using System.Collections.Generic;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;

namespace Veyra.Core.Telemetry;

/// <summary>Where a record came from: the causal chain from activity to action to observation to record.</summary>
/// <param name="Record">The record identifier.</param>
/// <param name="Activity">The activity that caused it.</param>
/// <param name="Action">The action that produced the observation.</param>
/// <param name="Observation">The observation the sensor rendered.</param>
/// <param name="ActionKind">The stable action kind.</param>
/// <param name="Label">Ground-truth label. Never written to learner outputs.</param>
/// <param name="ScenarioId">The scenario, if any.</param>
/// <param name="StepId">The scenario step, if any.</param>
public sealed record ProvenanceEntry(
    RecordId Record,
    ulong Activity,
    ulong Action,
    ulong Observation,
    string ActionKind,
    CausalLabel Label,
    string? ScenarioId,
    string? StepId);

/// <summary>Receives the records of a run in final per-sink order, with their provenance.</summary>
public interface ISimulationOutput
{
    /// <summary>Announces a sink before its first record.</summary>
    /// <param name="sink">The sink.</param>
    void DeclareSink(SinkInfo sink);

    /// <summary>Writes one record in the sink's final order.</summary>
    /// <param name="sink">The sink.</param>
    /// <param name="record">The record with its sequence.</param>
    /// <param name="provenance">The record's provenance.</param>
    void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance);

    /// <summary>Signals that the run ended and all records were written.</summary>
    void Complete();
}

internal sealed record PendingRecord(TelemetryRecord Record, ObservationEnvelope Cause);

/// <summary>A deployed source that renders observations into source-native records.</summary>
internal interface ISensor
{
    void Render(in ObservationEnvelope observation, SensorContext context);
}

/// <summary>Services available to a sensor while rendering.</summary>
internal sealed class SensorContext
{
    private readonly TelemetryRouter _router;

    internal SensorContext(TelemetryRouter router, DeterministicRandom random)
    {
        _router = router;
        Random = random;
    }

    public DeterministicRandom Random { get; }

    internal ObservationEnvelope Current { get; set; }

    public void Write(SinkId sink, TelemetryRecord record, SimInstant writeTime) => _router.Write(sink, record, writeTime, Current);
}

/// <summary>Routes observations to sensors and owns the per-sink buffers.</summary>
internal sealed class TelemetryRouter : IObservationSink
{
    private readonly Dictionary<uint, List<(ISensor Sensor, SensorContext Context)>> _hostSensors = [];
    private readonly List<(ISensor Sensor, SensorContext Context)> _networkSensors = [];
    private readonly Dictionary<uint, SinkInfo> _sinks = [];
    private readonly Dictionary<uint, SinkBuffer<PendingRecord>> _buffers = [];
    private readonly List<SinkBuffer<PendingRecord>> _active = [];
    private readonly HashSet<uint> _activeIds = [];
    private readonly ISimulationOutput _output;
    private readonly SimInstant _windowStart;
    private readonly SimInstant _windowEnd;
    private SimInstant _nextDue = SimInstant.MaxValue;

    public TelemetryRouter(ISimulationOutput output, SimInstant windowStart, SimInstant windowEnd)
    {
        _output = output;
        _windowStart = windowStart;
        _windowEnd = windowEnd;
    }

    public SinkInfo AddSink(SinkInfo sink)
    {
        _sinks.Add(sink.Id.Value, sink);
        _buffers.Add(sink.Id.Value, new SinkBuffer<PendingRecord>(sink.Id, sink.InitialSequence));
        _output.DeclareSink(sink);
        return sink;
    }

    public void AddHostSensor(HostId host, ISensor sensor, DeterministicRandom random)
    {
        if (!_hostSensors.TryGetValue(host.Value, out List<(ISensor, SensorContext)>? list))
        {
            list = [];
            _hostSensors.Add(host.Value, list);
        }

        list.Add((sensor, new SensorContext(this, random)));
    }

    public void AddNetworkSensor(ISensor sensor, DeterministicRandom random) => _networkSensors.Add((sensor, new SensorContext(this, random)));

    public void Accept(in ObservationEnvelope observation)
    {
        ImmutableArray<HostId> hosts = observation.Payload.LocalHosts;
        for (int index = 0; index < hosts.Length; index++)
        {
            HostId host = hosts[index];
            if (index > 0 && hosts.IndexOf(host) < index)
            {
                continue;
            }

            if (_hostSensors.TryGetValue(host.Value, out List<(ISensor Sensor, SensorContext Context)>? list))
            {
                foreach ((ISensor sensor, SensorContext context) in list)
                {
                    context.Current = observation;
                    sensor.Render(in observation, context);
                }
            }
        }

        if (observation.Payload.NetworkVisible)
        {
            foreach ((ISensor sensor, SensorContext context) in _networkSensors)
            {
                context.Current = observation;
                sensor.Render(in observation, context);
            }
        }
    }

    public void Advance(SimInstant now)
    {
        if (now < _nextDue)
        {
            return;
        }

        Flush(now);
    }

    public void Complete()
    {
        foreach (SinkBuffer<PendingRecord> buffer in _active)
        {
            SinkInfo sink = _sinks[SinkOf(buffer)];
            buffer.FlushAll(r => Emit(sink, r));
        }

        _active.Clear();
        _output.Complete();
    }

    internal void Write(SinkId sink, TelemetryRecord record, SimInstant writeTime, ObservationEnvelope cause)
    {
        SinkBuffer<PendingRecord> buffer = _buffers[sink.Value];
        buffer.Write(writeTime, new PendingRecord(record, cause));
        if (_activeIds.Add(sink.Value))
        {
            _active.Add(buffer);
        }

        if (writeTime < _nextDue)
        {
            _nextDue = writeTime;
        }
    }

    private void Flush(SimInstant now)
    {
        SimInstant due = SimInstant.MaxValue;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            SinkBuffer<PendingRecord> buffer = _active[i];
            uint id = SinkOf(buffer);
            SinkInfo sink = _sinks[id];
            buffer.AdvanceWatermark(now, r => Emit(sink, r));
            if (buffer.Pending == 0)
            {
                _active.RemoveAt(i);
                _activeIds.Remove(id);
            }
            else if (buffer.EarliestWriteTime is { } earliest && earliest < due)
            {
                due = earliest;
            }
        }

        _nextDue = due;
    }

    private static uint SinkOf(SinkBuffer<PendingRecord> buffer) => buffer.Sink.Value;

    private void Emit(SinkInfo sink, SequencedRecord<PendingRecord> r)
    {
        ObservationEnvelope cause = r.Record.Cause;
        if (cause.Time < _windowStart || cause.Time >= _windowEnd)
        {
            return;
        }

        ProvenanceEntry provenance = new(
            r.Id,
            cause.Cause.Activity.Value,
            cause.Action.Value,
            cause.Id.Value,
            cause.ActionKind,
            cause.Cause.Label,
            cause.Cause.ScenarioId,
            cause.Cause.StepId);
        _output.Write(sink, new SequencedRecord<TelemetryRecord>(r.Id, r.WriteTime, r.Record.Record), provenance);
    }
}
