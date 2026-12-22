using System;
using System.Diagnostics;
using System.Threading;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Simulation;

/// <summary>M01-AT-5 (cancellation part): a long run stops within one second of cancellation and leaves no partial work running.</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
public sealed class CancellationTests
{
    // Cancels from inside the run and times from that moment. A timer (CancelAfter) fires on the thread pool, which can be
    // seconds late when other tests keep every core busy, and that delay is not part of the engine's cancellation time.
    [Fact]
    public void A_Long_Run_Completes_Cancellation_Within_One_Second()
    {
        var spec = new RunSpecification(1, ScenarioIds.AdminDiscovery, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 30, 60, 1);
        using var cancellation = new CancellationTokenSource();
        var output = new CancellingOutput(cancellation, cancelAt: 20_000);
        Action act = () => RunGenerator.Generate(spec, BuiltInContent.Model, output, cancellation.Token);
        act.Should().Throw<OperationCanceledException>();
        output.SinceCancellation.Stop();

        output.Written.Should().BeGreaterThanOrEqualTo(20_000, "the run was cancelled while it was producing records");
        output.Completed.Should().BeFalse("a cancelled run must not report completion");
        output.SinceCancellation.Elapsed.TotalSeconds.Should().BeLessThan(1.0, "cancellation must complete within 1 s");
    }

    private sealed class CancellingOutput(CancellationTokenSource cancellation, int cancelAt) : ISimulationOutput
    {
        public Stopwatch SinceCancellation { get; } = new();

        public int Written { get; private set; }

        public bool Completed { get; private set; }

        public void DeclareSink(SinkInfo sink)
        {
        }

        public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
        {
            if (++Written == cancelAt)
            {
                SinceCancellation.Start();
                cancellation.Cancel();
            }
        }

        public void Complete() => Completed = true;
    }
}
