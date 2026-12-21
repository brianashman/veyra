using System.Collections.Generic;
using System.Linq;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;

namespace Veyra.Tests.TestInfrastructure;

/// <summary>Keeps every sink and record of a run in memory for assertions.</summary>
internal sealed class RecordingOutput : ISimulationOutput
{
    public Dictionary<uint, SinkInfo> Sinks { get; } = [];

    public Dictionary<uint, List<(SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)>> Records { get; } = [];

    public IEnumerable<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)> All
        => Records.SelectMany(pair => pair.Value.Select(r => (Sinks[pair.Key], r.Record, r.Provenance)));

    public void DeclareSink(SinkInfo sink)
    {
        Sinks[sink.Id.Value] = sink;
        Records[sink.Id.Value] = [];
    }

    public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance) => Records[sink.Id.Value].Add((record, provenance));

    public void Complete()
    {
    }
}
