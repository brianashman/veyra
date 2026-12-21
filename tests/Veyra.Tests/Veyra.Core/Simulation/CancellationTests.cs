using System;
using System.Diagnostics;
using System.Threading;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Simulation;

/// <summary>M01-AT-5 (cancellation part): a long run stops within one second of cancellation and leaves no partial work running.</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
public sealed class CancellationTests
{
    [Fact]
    public void A_Long_Run_Completes_Cancellation_Within_One_Second()
    {
        var spec = new RunSpecification(1, ScenarioIds.AdminDiscovery, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 30, 60, 1);
        using var cancellation = new CancellationTokenSource();
        var output = new RecordingOutput();
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(250));
        var watch = Stopwatch.StartNew();
        Action act = () => RunGenerator.Generate(spec, BuiltInContent.Model, output, cancellation.Token);
        act.Should().Throw<OperationCanceledException>();
        watch.Stop();
        watch.Elapsed.TotalSeconds.Should().BeLessThan(1.25, "cancellation was requested after 0.25 s and must complete within 1 s");
    }
}
