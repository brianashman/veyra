using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Content.Locking;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Infrastructure;

/// <summary>CP-AT-08, M11-AT-2, M11-AT-3 and CT-4.</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Determinism)]
public sealed class LockReplayTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "veyra-lock-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static GenerateRequest Request(RunSpecification spec, string id) => new(spec, "lock", ExportProfiles.Native, [ExportFormatIds.EvtxXml], id, new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");

    // CP-AT-08 / M11-AT-3: a run regenerated from its stored specification and locked content has the same canonical digest.
    [Fact]
    public void Regenerating_From_The_Stored_Specification_And_Lock_Reproduces_The_Canonical_Digest()
    {
        var spec = new RunSpecification(77, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 14, 1, null, [new ScenarioFact("nights", "3")]);
        GeneratedRun first = RunService.Generate(Request(spec, "01LOCKLOCKLOCKLOCKLOCKLOCK"), new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        string directory = Path.Combine(_root, first.FolderName);
        using FileStream stream = File.OpenRead(Path.Combine(directory, "content.lock.json"));
        var locked = ContentLock.ReadFrom(stream);
        locked.Packs.Should().ContainSingle().Which.Digest.Should().Be(BuiltInContent.Catalog.Digest);
        locked.Items.SensorPosture.Should().Be("veyra.core/baseline-recommended");

        RunSpecification replay = global::Veyra.Cli.Commands.SpecReader.Read(directory);
        replay.Should().BeEquivalentTo(first.Summary.Specification with { Parameters = replay.Parameters }, options => options.Excluding(s => s.Parameters));
        replay.Parameters.Should().Equal(first.Summary.Specification.Parameters);
        GeneratedRun second = RunService.Generate(Request(replay, "01LOCKLOCKLOCKLOCKLOCKLOCL"), new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        second.Canonical.CanonicalDigest.Should().Be(first.Canonical.CanonicalDigest);
        second.DeterminismKey.Should().Be(first.DeterminismKey);
    }

    // M11-AT-2: verify detects any modified byte in canonical files.
    [Fact]
    public void Verify_Detects_A_Single_Modified_Byte_In_A_Canonical_File()
    {
        var spec = new RunSpecification(78, ScenarioIds.StaleMobileLockouts, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 10, 1);
        GeneratedRun run = RunService.Generate(Request(spec, "01VERIFYVERIFYVERIFYVERIFY0"), new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        string directory = Path.Combine(_root, run.FolderName);
        RunFolder.Verify(directory).Should().BeEmpty();
        string file = Directory.GetFiles(Path.Combine(directory, "telemetry", "canonical", "sinks"), "*.jsonl").OrderByDescending(f => new FileInfo(f).Length).First();
        byte[] bytes = File.ReadAllBytes(file);
        bytes[bytes.Length / 2] ^= 0x01;
        File.WriteAllBytes(file, bytes);
        RunFolder.Verify(directory).Should().NotBeEmpty();
    }

    // CT-4 / VY2101: a window that runs far past the catalogs' curated horizon is refused unless projected versions are allowed.
    [Fact]
    public void A_Window_Past_The_Catalog_Horizon_Is_Refused_Unless_Projected_Versions_Are_Allowed()
    {
        var late = SimInstant.FromUtc(2027, 3, 1, 6, 0, 0);
        var refused = new RunSpecification(1, ScenarioIds.AdminDiscovery, late, 7, 10, 1);
        Action act = () => RunService.Generate(Request(refused, "01HORIZONHORIZONHORIZON00"), new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        act.Should().Throw<ScenarioPlanningException>().Which.Code.Should().Be("VY2101");

        GeneratedRun allowed = RunService.Generate(Request(refused with { AllowProjectedVersions = true }, "01HORIZONHORIZONHORIZON01"), new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        allowed.Summary.ProjectedCatalogs.Should().NotBeEmpty();
        File.ReadAllText(Path.Combine(_root, allowed.FolderName, "run.json")).Should().Contain("projectedCatalogs");
        File.ReadAllText(Path.Combine(_root, allowed.FolderName, "spec.json")).Should().Contain("\"allowProjectedVersions\": true");
    }
}
