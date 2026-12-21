using System;
using System.Collections.Generic;
using System.Globalization;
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

/// <summary>
/// QA-2 / P1-5 / EX-AT-03: canonical digests are pinned in <c>eng/determinism/golden-digests.txt</c>. Every OS runs this test (JIT) and the AOT smoke
/// scripts check the same file (Native AOT), so a green matrix means identical digests on Windows, Linux and macOS, JIT and AOT.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Categories.Determinism)]
public sealed class CrossPlatformDeterminismTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "veyra-det-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string, ulong, int, int, int, string> Goldens
    {
        get
        {
            var data = new TheoryData<string, ulong, int, int, int, string>();
            foreach (string line in File.ReadAllLines(Path.Combine(FindRoot(), "eng", "determinism", "golden-digests.txt")).Where(l => l.Length > 0 && l[0] != '#'))
            {
                string[] p = line.Split(' ');
                data.Add(p[0], ulong.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture), int.Parse(p[3], CultureInfo.InvariantCulture), int.Parse(p[4], CultureInfo.InvariantCulture), p[5]);
            }

            return data;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void Canonical_Digest_Matches_The_Pinned_Value(string scenario, ulong seed, int employees, int days, int warmUp, string expected)
    {
        SimInstant start = RunGenerator.HeadquartersTimeZone(BuiltInContent.Model).ToUtc(new DateOnly(2026, 3, 2), TimeOnly.MinValue);
        var spec = new RunSpecification(seed, scenario, start, days, employees, warmUp);
        var request = new GenerateRequest(spec, "det", ExportProfiles.Native, [ExportFormatIds.EvtxXml], "01DETERMINISMDETERMINISM00", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");
        GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        ("sha256:" + run.Canonical.CanonicalDigest).Should().Be(expected, "the generator output changed; if that was intended, regenerate eng/determinism/golden-digests.txt");
    }

    [Fact]
    public void Pinned_File_Covers_Every_Phase1_Scenario()
    {
        IEnumerable<string> scenarios = File.ReadAllLines(Path.Combine(FindRoot(), "eng", "determinism", "golden-digests.txt")).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(' ')[0]);
        scenarios.Should().BeEquivalentTo(ScenarioIds.All);
    }

    private static string FindRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Veyra.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new InvalidOperationException("Repository root not found.");
    }
}
