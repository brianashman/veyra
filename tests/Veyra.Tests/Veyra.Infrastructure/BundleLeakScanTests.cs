using System;
using System.IO;
using System.IO.Compression;
using AwesomeAssertions;
using Veyra.Infrastructure.Runs;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Infrastructure;

/// <summary>EX-AT-04: the learner bundle scanner finds instructor files, labels and Veyra fields.</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Safety)]
public sealed class BundleLeakScanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "veyra-scan-" + Guid.NewGuid().ToString("N"));

    public BundleLeakScanTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("instructor/answer-key.json", "{}", "forbidden path")]
    [InlineData("telemetry/canonical/provenance/records.jsonl", "{}", "forbidden path")]
    [InlineData("world/world.json", "{}", "forbidden path")]
    [InlineData("spec.json", "{}", "forbidden file")]
    [InlineData("exports/native/x.jsonl", "{\"label\":\"Malicious\"}", "forbidden content")]
    [InlineData("exports/native/x.jsonl", "{\"veyra.record_id\":\"r-1\"}", "veyra.* field")]
    [InlineData("exports/native/x.jsonl", "{\"veyra\":{\"record_id\":\"r-1\"}}", "veyra.* field")]
    public void Leaks_Are_Found(string entry, string content, string expectedFinding)
    {
        string zip = Path.Combine(_root, "b.zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write(content);
        }

        BundleBuilder.ScanLearnerBundle(zip, allowVeyraFields: false).Should().Contain(f => f.Contains(expectedFinding, StringComparison.Ordinal));
    }

    [Fact]
    public void Enriched_Fields_Are_Allowed_When_Chosen_Explicitly_But_Instructor_Files_Never_Are()
    {
        string zip = Path.Combine(_root, "c.zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(archive.CreateEntry("exports/enriched/x.jsonl").Open()))
            {
                w.Write("{\"veyra\":{\"record_id\":\"r-1\"}}");
            }

            using var w2 = new StreamWriter(archive.CreateEntry("instructor/answer-key.json").Open());
            w2.Write("{}");
        }

        BundleBuilder.ScanLearnerBundle(zip, allowVeyraFields: true).Should().ContainSingle().Which.Should().Contain("instructor/");
    }
}
