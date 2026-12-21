using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;

namespace Veyra.Benchmarks;

/// <summary>
/// Builds the QA-1 realism-review samples (acceptance criteria §5): for each source, 200 records stratified by event kind and time of day, from the golden
/// run and from one run with a different seed, rendered in the native formats, plus the records a reviewer walks along each scenario pivot.
/// <c>dotnet run -c Release --project benchmarks/Veyra.Benchmarks -- review-package --out docs/review/qa-1/samples</c>.
/// </summary>
internal static class ReviewPackage
{
    private const int SamplePerSource = 200;
    private const ulong GoldenSeed = 20260101;
    private const ulong OtherSeed = 20260202;
    private const int Employees = 25;
    private const int Days = 7;
    private static int _counter;

    public static int Run(string output)
    {
        if (Directory.Exists(output))
        {
            Directory.Delete(output, recursive: true);
        }

        Directory.CreateDirectory(output);
        string temp = Path.Combine(Path.GetTempPath(), "veyra-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            StringBuilder index = new();
            index.Append("# Generated sample index\n\n| Run | Scenario | Seed | Employees | Days | Records | Canonical digest |\n|---|---|---|---|---|---|---|\n");
            foreach ((string name, string scenario, ulong seed) in new[]
            {
                ("golden-rdp-password-spray", ScenarioIds.RdpPasswordSpray, GoldenSeed),
                ("other-seed-rdp-password-spray", ScenarioIds.RdpPasswordSpray, OtherSeed),
            })
            {
                (string directory, GeneratedRun run) = Generate(temp, scenario, seed);
                Samples(directory, Path.Combine(output, name));
                index.Append(string.Create(CultureInfo.InvariantCulture, $"| {name} | {scenario} | {seed} | {Employees} | {Days} | {run.Canonical.TotalRecords} | `{run.Canonical.CanonicalDigest[..16]}…` |\n"));
            }

            foreach (string scenario in ScenarioIds.All)
            {
                (string directory, GeneratedRun run) = Generate(temp, scenario, GoldenSeed);
                PivotWalk(directory, run, Path.Combine(output, "pivots", scenario));
                if (scenario != ScenarioIds.RdpPasswordSpray)
                {
                    index.Append(string.Create(CultureInfo.InvariantCulture, $"| pivots/{scenario} | {scenario} | {GoldenSeed} | {Employees} | {Days} | {run.Canonical.TotalRecords} | `{run.Canonical.CanonicalDigest[..16]}…` |\n"));
                }
            }

            File.WriteAllText(Path.Combine(output, "INDEX.md"), index.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
            return 0;
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static (string Directory, GeneratedRun Run) Generate(string temp, string scenario, ulong seed)
    {
        SimInstant start = RunGenerator.HeadquartersTimeZone(BuiltInContent.Model).ToUtc(new DateOnly(2026, 3, 2), TimeOnly.MinValue);
        var spec = new RunSpecification(seed, scenario, start, Days, Employees, 2);
        string id = "01REVIEW" + seed.ToString("D12", CultureInfo.InvariantCulture) + (++_counter).ToString("D6", CultureInfo.InvariantCulture);
        var request = new GenerateRequest(spec, "review", ExportProfiles.Native, [ExportFormatIds.EvtxXml], id, new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "review");
        GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(temp));
        return (Path.Combine(temp, run.FolderName), run);
    }

    private static ImmutableArray<(SinkInfo Sink, string File)> ReadSinks(string directory)
    {
        using FileStream manifest = File.OpenRead(Path.Combine(directory, "telemetry", "canonical", "manifest.json"));
        return CanonicalReader.ReadSinks(manifest);
    }

    private static IEnumerable<SequencedRecord<TelemetryRecord>> Read(string directory, SinkInfo sink, string file)
    {
        using FileStream stream = File.OpenRead(Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar)));
        foreach (SequencedRecord<TelemetryRecord> record in CanonicalReader.ReadRecords(sink, stream).ToList())
        {
            yield return record;
        }
    }

    private static void Samples(string directory, string output)
    {
        ImmutableArray<(SinkInfo Sink, string File)> sinks = ReadSinks(directory);
        var selected = new List<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record)>();
        foreach (IGrouping<string, (SinkInfo Sink, string File)> source in sinks.GroupBy(s => s.Sink.Source).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Dictionary<(string Kind, int Bucket), List<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record)>> strata = [];
            foreach ((SinkInfo sink, string file) in source)
            {
                foreach (SequencedRecord<TelemetryRecord> record in Read(directory, sink, file))
                {
                    (string, int) key = (KindOf(record.Record), (int)(record.Record.Timestamp.ToDateTimeUtc().TimeOfDay.TotalHours / 6));
                    if (!strata.TryGetValue(key, out List<(SinkInfo, SequencedRecord<TelemetryRecord>)>? list))
                    {
                        strata[key] = list = [];
                    }

                    list.Add((sink, record));
                }
            }

            // Round-robin over the strata, taking records spread across each stratum by a fixed stride, until the sample is full.
            List<(string Kind, int Bucket)> order = [.. strata.Keys.OrderBy(k => k.Kind, StringComparer.Ordinal).ThenBy(k => k.Bucket)];
            Dictionary<(string Kind, int Bucket), int> taken = [];
            int count = 0;
            for (int round = 0; count < SamplePerSource && order.Count > 0; round++)
            {
                bool any = false;
                foreach ((string Kind, int Bucket) key in order)
                {
                    List<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record)> list = strata[key];
                    if (round >= list.Count || count >= SamplePerSource)
                    {
                        continue;
                    }

                    int index = (int)(((long)round * 2654435761L + (key.Kind.Length * 97) + key.Bucket) % list.Count);
                    int slot = (index + round) % list.Count;
                    selected.Add(list[slot]);
                    taken[key] = taken.GetValueOrDefault(key) + 1;
                    count++;
                    any = true;
                }

                if (!any)
                {
                    break;
                }
            }
        }

        // Duplicates can occur when a stratum is smaller than the rounds; keep the first of each record.
        List<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record)> unique = [.. selected.GroupBy(s => s.Record.Id.ToString()).Select(g => g.First()).OrderBy(s => s.Sink.Id.Value).ThenBy(s => s.Record.Id.Sequence)];
        Export(unique, output);
        File.WriteAllText(
            Path.Combine(output, "SELECTION.md"),
            string.Join('\n', unique.GroupBy(u => u.Sink.Source).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"- `{g.Key}`: {g.Count()} records, {g.Select(r => KindOf(r.Record.Record)).Distinct().Count()} kinds")) + "\n");
    }

    private static string KindOf(TelemetryRecord record) => record switch
    {
        WindowsEventRecord w => w.Channel + " " + w.EventId.ToString(CultureInfo.InvariantCulture),
        ZeekDnsRecord z => "dns " + z.QTypeName + " " + z.RCodeName,
        FirewallLogRecord f => "filterlog " + f.Action + " " + f.Direction + " " + f.ProtocolName + " " + (f.DestinationPort == 3389 ? "rdp" : "other"),
        _ => record.Source,
    };

    private static void Export(List<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record)> records, string output)
    {
        Directory.CreateDirectory(output);
        var options = new ExportOptions(ExportProfiles.Native, [ExportFormatIds.EvtxXml, ExportFormatIds.ZeekTsv, ExportFormatIds.SyslogFile], RunGenerator.HeadquartersTimeZone(BuiltInContent.Model), SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), SimInstant.FromUtc(2026, 3, 9, 6, 0, 0), WriteProvenance: false, WriteCanonical: false);
        var writer = new RunOutputWriter(new DirectoryOutputStore(output), options);
        foreach (SinkInfo sink in records.Select(r => r.Sink).DistinctBy(s => s.Id.Value))
        {
            writer.DeclareSink(sink);
        }

        var none = new ProvenanceEntry(default, 0, 0, 0, string.Empty, CausalLabel.Benign, null, null);
        foreach ((SinkInfo sink, SequencedRecord<TelemetryRecord> record) in records)
        {
            writer.Write(sink, record, none);
        }

        writer.Complete();
        string exports = Path.Combine(output, "exports", "native");
        foreach (string file in Directory.GetFiles(output, "*", SearchOption.AllDirectories).Where(f => !f.StartsWith(exports, StringComparison.Ordinal) && !f.EndsWith("SELECTION.md", StringComparison.Ordinal)))
        {
            File.Delete(file);
        }
    }

    private static void PivotWalk(string directory, GeneratedRun run, string output)
    {
        Directory.CreateDirectory(output);
        ScenarioReport report = run.Summary.Scenario;
        HashSet<string> wanted = [.. report.Expectations.SelectMany(e => new[] { e.FirstRecord, e.LastRecord }).Where(r => r.Length > 0), .. report.Answers.SelectMany(a => a.Records)];
        List<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record)> records = [];
        foreach ((SinkInfo sink, string file) in ReadSinks(directory))
        {
            foreach (SequencedRecord<TelemetryRecord> record in Read(directory, sink, file))
            {
                if (wanted.Contains(record.Id.ToString()))
                {
                    records.Add((sink, record));
                }
            }
        }

        Export([.. records.OrderBy(r => r.Record.Record.Timestamp)], Path.Combine(output, "pivot-records"));
        StringBuilder walk = new();
        walk.Append("# Pivot walk: ").Append(report.Title).Append("\n\nPosture: `").Append(report.Posture).Append("`. Walk the steps in order from the first observable artifact to the last; record each break as a finding.\n\n");
        walk.Append("## Timeline\n\n| Step | Label | Start (UTC) | End (UTC) | Outcome |\n|---|---|---|---|---|\n");
        foreach (StepReport step in report.Steps)
        {
            walk.Append(string.Create(CultureInfo.InvariantCulture, $"| {step.Id} ({step.Activity}) | {step.Label} | {step.Start} | {step.End} | {step.Outcome} |\n"));
        }

        walk.Append("\n## Expectations and the records that satisfy them\n\n| Expectation | Source | Status | Count | First record | Last record |\n|---|---|---|---|---|---|\n");
        foreach (ExpectationResult e in report.Expectations)
        {
            walk.Append(string.Create(CultureInfo.InvariantCulture, $"| {e.Id} (step {e.Step}) | {e.Source} | {e.Status} | {e.Count} ({e.Constraint}) | `{e.FirstRecord}` | `{e.LastRecord}` |\n"));
        }

        walk.Append("\n## Questions and resolved answers\n\n| Question | Answer | Evidence records |\n|---|---|---|\n");
        foreach (QuestionReport q in report.Questions)
        {
            ResolvedAnswer? answer = report.Answers.FirstOrDefault(a => a.Ref == q.Ref);
            walk.Append("| ").Append(q.Prompt.Replace("|", "\\|", StringComparison.Ordinal)).Append(" | ").Append(answer?.Value ?? string.Empty).Append(" | ").Append(string.Join(", ", answer?.Records ?? [])).Append(" |\n");
        }

        walk.Append("\nThe records named above are rendered natively under `pivot-records/exports/native/`. Records are identified by `r-<sink>-<sequence>`; the native coordinates are the host, channel and `EventRecordID` (Windows), the `uid` (Zeek) or the line (filterlog).\n");
        File.WriteAllText(Path.Combine(output, "PIVOT-WALK.md"), walk.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
