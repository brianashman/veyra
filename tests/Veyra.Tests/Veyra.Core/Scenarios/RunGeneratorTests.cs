using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Scenarios;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class RunGeneratorTests
{
    private static readonly SimInstant _start = SimInstant.FromUtc(2026, 3, 2, 6, 0, 0);

    private sealed class Collector : ISimulationOutput
    {
        public Dictionary<uint, SinkInfo> Sinks { get; } = [];

        public Dictionary<uint, List<(SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)>> Records { get; } = [];

        public bool Completed { get; private set; }

        public void DeclareSink(SinkInfo sink)
        {
            Sinks[sink.Id.Value] = sink;
            Records[sink.Id.Value] = [];
        }

        public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance) => Records[sink.Id.Value].Add((record, provenance));

        public void Complete() => Completed = true;

        public string Fingerprint()
        {
            var lines = new List<string>();
            foreach (uint sink in Records.Keys.OrderBy(k => k))
            {
                foreach ((SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance) in Records[sink])
                {
                    lines.Add(string.Create(CultureInfo.InvariantCulture, $"{sink}|{record.Id.Value}|{record.Record.Timestamp.UtcTicks}|{record.Record.GetType().Name}|{provenance.ActionKind}|{provenance.Label}|{record.Record}"));
                }
            }

            return string.Join('\n', lines);
        }
    }

    public static TheoryData<string> Scenarios => new(ScenarioIds.All);

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Same_Specification_Yields_Identical_Output(string scenario)
    {
        var spec = new RunSpecification(42, scenario, _start, Days: 3, Employees: 12, WarmUpDays: 1);
        var a = new Collector();
        var b = new Collector();
        RunGenerator.Generate(spec, BuiltInContent.Datasets, a, TestContext.Current.CancellationToken);
        RunGenerator.Generate(spec, BuiltInContent.Datasets, b, TestContext.Current.CancellationToken);
        a.Completed.Should().BeTrue();
        a.Fingerprint().Should().Be(b.Fingerprint());
        a.Records.Values.Sum(r => r.Count).Should().BeGreaterThan(500);
    }

    [Fact]
    public void Different_Seeds_Yield_Different_Output()
    {
        var a = new Collector();
        var b = new Collector();
        RunGenerator.Generate(new RunSpecification(1, ScenarioIds.RdpPasswordSpray, _start, 2, 12, 1), BuiltInContent.Datasets, a, TestContext.Current.CancellationToken);
        RunGenerator.Generate(new RunSpecification(2, ScenarioIds.RdpPasswordSpray, _start, 2, 12, 1), BuiltInContent.Datasets, b, TestContext.Current.CancellationToken);
        a.Fingerprint().Should().NotBe(b.Fingerprint());
    }

    [Fact]
    public void Records_Are_Ordered_Per_Sink_And_Sequenced_Consecutively_Without_Warmup_Leakage()
    {
        var output = new Collector();
        RunSummary summary = RunGenerator.Generate(new RunSpecification(7, ScenarioIds.RdpPasswordSpray, _start, 2, 12, 2), BuiltInContent.Datasets, output, TestContext.Current.CancellationToken);
        foreach ((uint sink, List<(SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)> records) in output.Records)
        {
            long previous = -1;
            foreach ((SequencedRecord<TelemetryRecord> record, _) in records)
            {
                if (previous >= 0)
                {
                    record.Id.Sequence.Should().Be(previous + 1);
                }

                previous = record.Id.Sequence;
            }
        }

        summary.Facts.Should().Contain(f => f.Key == "compromised_account");
        output.Records.Values.SelectMany(r => r).Select(r => r.Provenance.Label).Should().Contain(CausalLabel.Malicious);
    }

    [Fact]
    public void Benign_Scenarios_Contain_No_Malicious_Provenance()
    {
        var output = new Collector();
        RunGenerator.Generate(new RunSpecification(7, ScenarioIds.StaleMobileLockouts, _start, 3, 12, 1), BuiltInContent.Datasets, output, TestContext.Current.CancellationToken);
        output.Records.Values.SelectMany(r => r).Select(r => r.Provenance.Label).Should().NotContain(CausalLabel.Malicious);
    }
}
