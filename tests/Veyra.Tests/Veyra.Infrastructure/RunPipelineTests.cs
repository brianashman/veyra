using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Infrastructure;

[Trait(TestTraits.Category, TestTraits.Categories.Determinism)]
public sealed class RunPipelineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "veyra-test-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Scenarios => new(ScenarioIds.All);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Generated_Run_Validates_Verifies_And_Bundles(string scenario)
    {
        GeneratedRun run = Generate(scenario, 11, ExportProfiles.Native, ExportFormatIds.All);
        string directory = Path.Combine(_root, "runs", run.FolderName);

        foreach (ValidationReport report in run.Reports)
        {
            report.Errors.Should().Be(0, report.Name + ": " + string.Join("; ", report.Checks.Where(c => !c.Passed && c.Severity == "error").Select(c => c.Id + " " + c.Detail)));
        }

        RunFolder.Verify(directory).Should().BeEmpty();
        RunFolder.Read(directory).CanonicalDigest.Should().Be("sha256:" + run.Canonical.CanonicalDigest);

        string zip = Path.Combine(_root, "learner.zip");
        BundleBuilder.Build(directory, zip, BundleKind.Learner);
        BundleBuilder.ScanLearnerBundle(zip, allowVeyraFields: false).Should().BeEmpty();
        BundleBuilder.Build(directory, Path.Combine(_root, "instructor.zip"), BundleKind.Instructor);
    }

    [Fact]
    public void Same_Specification_Gives_Same_Canonical_Digest_And_Different_Seed_Does_Not()
    {
        string a = Generate(ScenarioIds.RdpPasswordSpray, 5, ExportProfiles.Native, [ExportFormatIds.EvtxXml]).Canonical.CanonicalDigest;
        string b = Generate(ScenarioIds.RdpPasswordSpray, 5, ExportProfiles.Native, [ExportFormatIds.EvtxXml]).Canonical.CanonicalDigest;
        string c = Generate(ScenarioIds.RdpPasswordSpray, 6, ExportProfiles.Native, [ExportFormatIds.EvtxXml]).Canonical.CanonicalDigest;
        a.Should().Be(b);
        a.Should().NotBe(c);
    }

    [Fact]
    public void Catalog_Reindex_Restores_Runs()
    {
        GeneratedRun run = Generate(ScenarioIds.StaleMobileLockouts, 3, ExportProfiles.Native, [ExportFormatIds.ZeekTsv]);
        using var catalog = RunCatalog.Open(Path.Combine(_root, "catalog.db"));
        catalog.Reindex(Path.Combine(_root, "runs")).Should().Be(1);
        catalog.Find(run.RunId[..8])!.Folder.Should().Be(run.FolderName);
        catalog.Reindex(Path.Combine(_root, "empty")).Should().Be(0);
        catalog.List().Should().BeEmpty();
    }

    private GeneratedRun Generate(string scenario, ulong seed, string profile, ImmutableArray<string> formats)
    {
        var spec = new RunSpecification(seed, scenario, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), Days: 3, Employees: 12, WarmUpDays: 1);
        string id = Guid.NewGuid().ToString("N")[..26].ToUpperInvariant();
        var request = new GenerateRequest(spec, "test", profile, formats, id, new DateTimeOffset(2026, 12, 21, 14, 32, 0, TimeSpan.Zero), "0.0.0-test");
        return RunService.Generate(request, new DirectoryRunLocation(Path.Combine(_root, "runs")), TestContext.Current.CancellationToken);
    }
}
