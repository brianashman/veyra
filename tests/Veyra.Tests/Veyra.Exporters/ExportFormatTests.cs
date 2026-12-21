using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AwesomeAssertions;
using nietras.SeparatedValues;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Exporters;

/// <summary>One generated golden run shared by the format tests.</summary>
public sealed class GoldenRunFixture : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "veyra-golden-" + Guid.NewGuid().ToString("N"));

    public GoldenRunFixture()
    {
        var spec = new RunSpecification(1, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), Days: 2, Employees: 10, WarmUpDays: 1);
        var request = new GenerateRequest(spec, "golden", ExportProfiles.Native, ExportFormatIds.All.Remove(ExportFormatIds.VcdJsonl), "01GOLDENGOLDENGOLDENGOLD0", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");
        Run = RunService.Generate(request, new DirectoryRunLocation(_root), TestContext.Current.CancellationToken);
        Directory = Path.Combine(_root, Run.FolderName);
        using FileStream manifest = File.OpenRead(Path.Combine(Directory, "telemetry", "canonical", "manifest.json"));
        Sinks = CanonicalReader.ReadSinks(manifest);
    }

    public GeneratedRun Run { get; }

    public string Directory { get; }

    public ImmutableArray<(SinkInfo Sink, string File)> Sinks { get; }

    public string Export(string format, string relative) => Path.Combine(Directory, "exports", "native", format, relative.Replace('/', Path.DirectorySeparatorChar));

    public IEnumerable<SequencedRecord<TelemetryRecord>> Records(SinkInfo sink, string file)
    {
        using FileStream stream = File.OpenRead(Path.Combine(Directory, file.Replace('/', Path.DirectorySeparatorChar)));
        foreach (SequencedRecord<TelemetryRecord> record in CanonicalReader.ReadRecords(sink, stream).ToList())
        {
            yield return record;
        }
    }

    public IEnumerable<(SinkInfo Sink, string File)> SinksOf(string source) => Sinks.Where(s => s.Sink.Source == source);

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_root))
        {
            System.IO.Directory.Delete(_root, recursive: true);
        }
    }
}

/// <summary>
/// Snapshot (EX-AT-01), well-formedness (EX-AT-06) and cross-format value equality (EX-AT-02) tests for every Phase 1 export format.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Categories.Snapshot)]
public sealed partial class ExportFormatTests : IClassFixture<GoldenRunFixture>
{
    private static readonly XNamespace _ns = "http://schemas.microsoft.com/win/2004/08/events/event";
    private readonly GoldenRunFixture _run;

    public ExportFormatTests(GoldenRunFixture run) => _run = run;

    // ---------------------------------------------------------------- EX-AT-01: golden snapshots

    [Fact]
    public void Snapshot_EvtxXml_Security()
        => SnapshotText(WindowsSink(SourceIds.WindowsSecurity, "Security", "RDS"), ExportFormatIds.EvtxXml, "Security.xml", "xml", 3);

    [Fact]
    public void Snapshot_EvtxXml_Sysmon()
        => SnapshotText(WindowsSink(SourceIds.WindowsSysmon, "Microsoft-Windows-Sysmon/Operational", "RDS"), ExportFormatIds.EvtxXml, "Microsoft-Windows-Sysmon-Operational.xml", "xml", 3);

    [Fact]
    public void Snapshot_EvtxXml_TerminalServices_UserData()
        => SnapshotText(WindowsSink(SourceIds.WindowsTerminalServices, "Microsoft-Windows-TerminalServices-RemoteConnectionManager/Operational", "RDS"), ExportFormatIds.EvtxXml, "Microsoft-Windows-TerminalServices-RemoteConnectionManager-Operational.xml", "xml", 3);

    [Fact]
    public void Snapshot_EvtxXml_System()
        => SnapshotText(WindowsSink(SourceIds.WindowsSystem, "System", "DC"), ExportFormatIds.EvtxXml, "System.xml", "xml", 3);

    [Fact]
    public void Snapshot_WinlogJsonl() => SnapshotText(WindowsSink(SourceIds.WindowsSecurity, "Security", "RDS"), ExportFormatIds.WinlogJsonl, "Security.jsonl", "jsonl", 3);

    [Fact]
    public void Snapshot_CsvFlat()
    {
        (SinkInfo sink, _) = WindowsSink(SourceIds.WindowsSecurity, "Security", "RDS");
        SnapshotPath(Path.Combine(_run.Directory, "exports", "native", ExportFormatIds.CsvFlat, sink.Source, sink.Host + "_Security.csv"), "csv", 4);
    }

    [Fact]
    public void Snapshot_ZeekTsv() => SnapshotPath(ZeekPath(ExportFormatIds.ZeekTsv), "log", 12);

    [Fact]
    public void Snapshot_ZeekJson() => SnapshotPath(ZeekPath(ExportFormatIds.ZeekJson), "jsonl", 4);

    [Fact]
    public void Snapshot_SyslogFile_PfSense()
        => SnapshotPath(Path.Combine(_run.Directory, "exports", "native", ExportFormatIds.SyslogFile, _run.SinksOf(SourceIds.FirewallPfSense).Single().Sink.Host, "filter.log"), "log", 6);

    [Fact]
    public void Snapshot_VcdJsonl_Canonical()
    {
        (SinkInfo sink, string file) = WindowsSink(SourceIds.WindowsSecurity, "Security", "RDS");
        SnapshotPath(Path.Combine(_run.Directory, file.Replace('/', Path.DirectorySeparatorChar)), "jsonl", 3, sink.Name);
    }

    // ---------------------------------------------------------------- EX-AT-06: well-formedness

    [Fact]
    public void EvtxXml_Files_Are_WellFormed_And_Contain_One_Event_Per_Record()
    {
        int files = 0;
        foreach ((SinkInfo sink, string file) in _run.Sinks.Where(s => s.Sink.Source.StartsWith("windows.", StringComparison.Ordinal)))
        {
            XDocument document = LoadXml(XmlPath(sink));
            document.Root!.Name.LocalName.Should().Be("Events");
            document.Root.Elements(_ns + "Event").Count().Should().Be(_run.Records(sink, file).Count(), sink.Name + " " + sink.Host);
            foreach (XElement e in document.Root.Elements(_ns + "Event").Take(50))
            {
                e.Element(_ns + "System")!.Element(_ns + "EventID")!.Value.Should().MatchRegex("^[0-9]+$");
                e.Element(_ns + "System")!.Element(_ns + "TimeCreated")!.Attribute("SystemTime")!.Value.Should().MatchRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7}Z$");
            }

            files++;
        }

        files.Should().BeGreaterThan(10);
    }

    [Fact]
    public void ZeekTsv_Header_And_Field_Counts_Match()
    {
        string[] lines = File.ReadAllLines(ZeekPath(ExportFormatIds.ZeekTsv));
        lines[0].Should().Be("#separator \\x09");
        string fields = lines.Single(l => l.StartsWith("#fields\t", StringComparison.Ordinal));
        string types = lines.Single(l => l.StartsWith("#types\t", StringComparison.Ordinal));
        int count = fields.Split('\t').Length - 1;
        types.Split('\t').Length.Should().Be(count + 1);
        lines.Where(l => l.Length > 0 && l[0] != '#').Should().OnlyContain(l => l.Split('\t', StringSplitOptions.None).Length == count);
        lines[^1].Should().StartWith("#close\t");
        lines.Count(l => !l.StartsWith('#')).Should().Be(_run.Records(_run.SinksOf(SourceIds.DnsZeek).Single().Sink, _run.SinksOf(SourceIds.DnsZeek).Single().File).Count());
    }

    [Fact]
    public void ZeekJson_Lines_Are_Objects_With_The_Documented_Keys()
    {
        string[] lines = File.ReadAllLines(ZeekPath(ExportFormatIds.ZeekJson));
        lines.Length.Should().BeGreaterThan(100);
        foreach (string line in lines)
        {
            using var document = JsonDocument.Parse(line);
            foreach (string key in new[] { "ts", "uid", "id.orig_h", "id.resp_h", "proto", "trans_id", "query", "qtype_name", "RD", "rejected" })
            {
                document.RootElement.TryGetProperty(key, out _).Should().BeTrue(key);
            }
        }
    }

    [Fact]
    public void Syslog_Lines_Follow_Rfc3164_And_Filterlog_Field_Counts()
    {
        string path = Path.Combine(_run.Directory, "exports", "native", ExportFormatIds.SyslogFile, _run.SinksOf(SourceIds.FirewallPfSense).Single().Sink.Host, "filter.log");
        string[] lines = File.ReadAllLines(path);
        lines.Length.Should().BeGreaterThan(20);
        Regex frame = SyslogFrame();
        foreach (string line in lines)
        {
            Match m = frame.Match(line);
            m.Success.Should().BeTrue(line);
            string[] csv = m.Groups["csv"].Value.Split(',');
            csv.Length.Should().Be(csv[16] == "tcp" ? 29 : 22, line);
        }
    }

    [Fact]
    public void CsvFlat_Files_RoundTrip_Through_Sep_With_Consistent_Columns()
    {
        foreach (string file in Directory.GetFiles(Path.Combine(_run.Directory, "exports", "native", ExportFormatIds.CsvFlat), "*.csv", SearchOption.AllDirectories))
        {
            if (new FileInfo(file).Length == 0)
            {
                continue;
            }

            using SepReader reader = Sep.New(',').Reader(o => o with { Unescape = true }).FromFile(file);
            int rows = 0;
            foreach (SepReader.Row row in reader)
            {
                row.ColCount.Should().Be(reader.Header.ColNames.Count);
                row["timestamp"].ToString().Should().NotBeEmpty();
                rows++;
            }

            rows.Should().BeGreaterThan(0, file);
        }
    }

    [Fact]
    public void Canonical_Files_Follow_VCD_Rules_And_Digests_Match()
    {
        foreach ((SinkInfo sink, string file) in _run.Sinks)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(_run.Directory, file.Replace('/', Path.DirectorySeparatorChar)));
            bytes.Should().NotContain((byte)'\r', "VCD-1 LF only");
            (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF).Should().BeFalse("VCD-1 no BOM");
            string text = Encoding.UTF8.GetString(bytes);
            text.Split('\n').Where(l => l.Length > 0).Should().OnlyContain(l => l == l.TrimEnd(), "VCD-1 no trailing whitespace");
            foreach (string line in text.Split('\n').Where(l => l.Length > 0).Take(20))
            {
                using var document = JsonDocument.Parse(line);
                document.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal("rid", "seq", "src", "t", "rec");
            }

            Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(_run.Run.Canonical.Sinks.Single(s => s.SinkId == sink.Id.Value).Sha256, "VCD-3");
        }
    }

    // ---------------------------------------------------------------- EX-AT-02: identical values across formats

    [Fact]
    public void Windows_Values_Are_Identical_Across_Canonical_Xml_Jsonl_And_Csv()
    {
        int compared = 0;
        foreach ((SinkInfo sink, string file) in _run.Sinks.Where(s => s.Sink.Source.StartsWith("windows.", StringComparison.Ordinal)))
        {
            var canonical = _run.Records(sink, file).ToList();
            if (canonical.Count == 0)
            {
                continue;
            }

            var xml = LoadXml(XmlPath(sink)).Root!.Elements(_ns + "Event").ToList();
            string[] jsonl = File.ReadAllLines(_run.Export(ExportFormatIds.WinlogJsonl, Safe(sink.Host) + "/" + Safe(sink.Channel) + ".jsonl"));
            string csvPath = Path.Combine(_run.Directory, "exports", "native", ExportFormatIds.CsvFlat, sink.Source, Safe(sink.Host) + "_" + Safe(sink.Channel) + ".csv");
            using SepReader csv = Sep.New(',').Reader(o => o with { Unescape = true }).FromFile(csvPath);
            List<string> csvData = [];
            List<string> csvIds = [];
            foreach (SepReader.Row row in csv)
            {
                csvData.Add(row["data"].ToString());
                csvIds.Add(row["event_id"].ToString());
            }

            xml.Count.Should().Be(canonical.Count);
            jsonl.Length.Should().Be(canonical.Count);
            csvData.Count.Should().Be(canonical.Count);
            for (int i = 0; i < canonical.Count; i += Math.Max(1, canonical.Count / 40))
            {
                var record = (WindowsEventRecord)canonical[i].Record;
                XElement system = xml[i].Element(_ns + "System")!;
                system.Element(_ns + "EventID")!.Value.Should().Be(record.EventId.ToString(CultureInfo.InvariantCulture));
                system.Element(_ns + "EventRecordID")!.Value.Should().Be((canonical[i].Id.Sequence + 1).ToString(CultureInfo.InvariantCulture));
                system.Element(_ns + "Computer")!.Value.Should().Be(record.Computer);
                string[] pairsXml = (record.PayloadKind == EventPayloadKind.EventData
                    ? xml[i].Element(_ns + "EventData")!.Elements().Select(e => (e.Attribute("Name")!.Value, e.Value))
                    : xml[i].Element(_ns + "UserData")!.Elements().Single().Elements().Select(e => (e.Name.LocalName, e.Value))).Select(p => p.Item1 + "=" + p.Item2).ToArray();
                string[] pairsCanonical = record.Data.Select(p => p.Key + "=" + p.Value).ToArray();
                pairsXml.Should().Equal(pairsCanonical);

                using var json = JsonDocument.Parse(jsonl[i]);
                JsonElement winlog = json.RootElement.GetProperty("winlog");
                winlog.GetProperty("event_id").GetString().Should().Be(record.EventId.ToString(CultureInfo.InvariantCulture));
                winlog.GetProperty("record_id").GetString().Should().Be((canonical[i].Id.Sequence + 1).ToString(CultureInfo.InvariantCulture));
                JsonElement data = winlog.GetProperty(record.PayloadKind == EventPayloadKind.EventData ? "event_data" : "user_data");
                data.EnumerateObject().Select(p => p.Name + "=" + p.Value.GetString()).Should().Equal(pairsCanonical);

                csvIds[i].Should().Be(record.EventId.ToString(CultureInfo.InvariantCulture));
                using var csvJson = JsonDocument.Parse(csvData[i]);
                csvJson.RootElement.EnumerateObject().Select(p => p.Name + "=" + p.Value.GetString()).Should().Equal(pairsCanonical);
                compared++;
            }
        }

        compared.Should().BeGreaterThan(100);
    }

    [Fact]
    public void Zeek_Values_Are_Identical_Across_Canonical_Tsv_And_Json()
    {
        (SinkInfo sink, string file) = _run.SinksOf(SourceIds.DnsZeek).Single();
        var canonical = _run.Records(sink, file).ToList();
        string[] tsv = File.ReadAllLines(ZeekPath(ExportFormatIds.ZeekTsv)).Where(l => !l.StartsWith('#')).ToArray();
        string[] json = File.ReadAllLines(ZeekPath(ExportFormatIds.ZeekJson));
        tsv.Length.Should().Be(canonical.Count);
        json.Length.Should().Be(canonical.Count);
        for (int i = 0; i < canonical.Count; i++)
        {
            var record = (ZeekDnsRecord)canonical[i].Record;
            string[] cells = tsv[i].Split('\t');
            using var document = JsonDocument.Parse(json[i]);
            JsonElement root = document.RootElement;
            cells[1].Should().Be(record.Uid);
            root.GetProperty("uid").GetString().Should().Be(record.Uid);
            cells[2].Should().Be(record.OrigHost);
            root.GetProperty("id.orig_h").GetString().Should().Be(record.OrigHost);
            cells[9].Should().Be(record.Query);
            root.GetProperty("query").GetString().Should().Be(record.Query);
            cells[0].Should().Be(root.GetProperty("ts").GetRawText());
            cells[21].Should().Be(record.Answers.IsEmpty ? "-" : string.Join(',', record.Answers));
            (root.TryGetProperty("answers", out JsonElement answers) ? string.Join(',', answers.EnumerateArray().Select(a => a.GetString())) : "-").Should().Be(cells[21]);
        }
    }

    [Fact]
    public void Firewall_Values_Are_Identical_Across_Canonical_And_Syslog()
    {
        (SinkInfo sink, string file) = _run.SinksOf(SourceIds.FirewallPfSense).Single();
        var canonical = _run.Records(sink, file).ToList();
        string[] lines = File.ReadAllLines(Path.Combine(_run.Directory, "exports", "native", ExportFormatIds.SyslogFile, sink.Host, "filter.log"));
        lines.Length.Should().Be(canonical.Count);
        for (int i = 0; i < canonical.Count; i++)
        {
            var record = (FirewallLogRecord)canonical[i].Record;
            string[] csv = SyslogFrame().Match(lines[i]).Groups["csv"].Value.Split(',');
            csv[0].Should().Be(record.RuleNumber.ToString(CultureInfo.InvariantCulture));
            csv[6].Should().Be(record.Action);
            csv[18].Should().Be(record.SourceIp);
            csv[19].Should().Be(record.DestinationIp);
            csv[21].Should().Be(record.DestinationPort.ToString(CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void Enriched_Profile_Adds_Only_Veyra_Reference_Fields_And_Never_Labels()
    {
        string root = Path.Combine(Path.GetTempPath(), "veyra-enriched-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(root);
            var options = new ExportOptions(ExportProfiles.Enriched, [ExportFormatIds.WinlogJsonl, ExportFormatIds.ZeekJson, ExportFormatIds.CsvFlat, ExportFormatIds.EvtxXml], global::Veyra.Core.Scenarios.RunGenerator.HeadquartersTimeZone(BuiltInContent.Model), SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), SimInstant.FromUtc(2026, 3, 3, 6, 0, 0), false, false);
            CanonicalReader.ExportTo(rel => File.OpenRead(Path.Combine(_run.Directory, rel.Replace('/', Path.DirectorySeparatorChar))), new RunOutputWriter(new DirectoryOutputStore(root), options));
            foreach (string file in System.IO.Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                if (new FileInfo(file).Length == 0)
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                if (file.EndsWith(".xml", StringComparison.Ordinal) && !text.Contains("<Event ", StringComparison.Ordinal))
                {
                    continue; // a channel that wrote no events
                }

                (text.Contains("veyra.record_id", StringComparison.Ordinal) || text.Contains("\"veyra\":{\"record_id\"", StringComparison.Ordinal)).Should().BeTrue(file);
                text.Should().NotContain("Malicious").And.NotContain("BenignSuspicious").And.NotContain("\"label\"");
            }
        }
        finally
        {
            System.IO.Directory.Delete(root, recursive: true);
        }
    }

    // ---------------------------------------------------------------- helpers

    private static string Safe(string text)
    {
        var builder = new StringBuilder();
        foreach (char c in text)
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-');
        }

        return builder.ToString();
    }

    private static XDocument LoadXml(string path)
    {
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    private (SinkInfo Sink, string File) WindowsSink(string source, string channel, string hostFragment)
        => _run.SinksOf(source).Single(s => s.Sink.Channel == channel && s.Sink.Host.Contains(hostFragment, StringComparison.Ordinal));

    private string XmlPath(SinkInfo sink) => _run.Export(ExportFormatIds.EvtxXml, Safe(sink.Host) + "/" + Safe(sink.Channel.Replace('/', '%')) + ".xml");

    private string ZeekPath(string format) => _run.Export(format, _run.SinksOf(SourceIds.DnsZeek).Single().Sink.Host + "/dns.log");

    private void SnapshotText((SinkInfo Sink, string File) sink, string format, string fileName, string extension, int events, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
        => SnapshotPath(_run.Export(format, Safe(sink.Sink.Host) + "/" + fileName), extension, events, null, name);

    private static void SnapshotPath(string path, string extension, int firstLines, string? note = null, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        _ = note;
        string text = File.ReadAllText(path);
        string[] lines = text.Split('\n');
        var snapshot = new StringBuilder();
        snapshot.Append("lines: ").Append(lines.Length - 1).Append('\n');
        snapshot.Append("sha256: ").Append(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))).Append('\n');
        snapshot.Append("--- first ").Append(firstLines).Append(" data lines ---\n");
        // For XML the wrapper lines are kept; for others the leading header lines count as data lines.
        foreach (string line in lines.Take(firstLines + (extension == "xml" ? 2 : 0)))
        {
            snapshot.Append(line).Append('\n');
        }

        SnapshotVerifier.Verify(snapshot.ToString(), "txt", variant: null, sourceFilePath: SourceFile(), testName: name);
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"^<134>[A-Z][a-z]{2} [ \d]\d \d\d:\d\d:\d\d \S+ filterlog\[\d+\]: (?<csv>.+)$")]
    private static partial Regex SyslogFrame();
}
