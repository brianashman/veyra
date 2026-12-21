using System;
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
public sealed class CanonicalExportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "veyra-canon-" + Guid.NewGuid().ToString("N"));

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
    public void Export_From_Canonical_Is_Byte_Identical_To_Export_At_Generation(string scenario)
    {
        var spec = new RunSpecification(21, scenario, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 2, 10, 1);
        var request = new GenerateRequest(spec, "t", ExportProfiles.Enriched, ExportFormatIds.All.Remove(ExportFormatIds.VcdJsonl), "01ABCDEFGHJKMNPQRSTVWXYZ00", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");
        GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(Path.Combine(_root, "runs")), TestContext.Current.CancellationToken);
        string directory = Path.Combine(_root, "runs", run.FolderName);

        string target = Path.Combine(_root, "again");
        Directory.CreateDirectory(target);
        var options = new ExportOptions(ExportProfiles.Enriched, request.Formats, RunGenerator.HeadquartersTimeZone(BuiltInContent.Model), spec.WindowStart, spec.WindowStart + TimeSpan.FromDays(spec.Days), false, false);
        CanonicalReader.ExportTo(rel => File.OpenRead(Path.Combine(directory, rel)), new RunOutputWriter(new DirectoryOutputStore(target), options));

        string original = Path.Combine(directory, "exports", "enriched");
        string[] files = Directory.GetFiles(original, "*", SearchOption.AllDirectories);
        files.Length.Should().BeGreaterThan(10);
        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(original, file);
            string copy = Path.Combine(target, "exports", "enriched", relative);
            File.Exists(copy).Should().BeTrue(relative);
            File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(file)).Should().BeTrue(relative + " differs");
        }

        Directory.GetFiles(Path.Combine(target, "exports", "enriched"), "*", SearchOption.AllDirectories).Length.Should().Be(files.Length);
    }
}
