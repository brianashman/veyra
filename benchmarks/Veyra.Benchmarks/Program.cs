using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Veyra.Application.Runs;
using Veyra.Content;
using Veyra.Content.Catalog;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;

namespace Veyra.Benchmarks;

/// <summary>
/// Measurement harness for the scale targets (architecture §9.8, QA-3, EX-AT-07). Run it in its own process so that the peak working set
/// belongs to the workload: <c>dotnet run -c Release --project benchmarks/Veyra.Benchmarks -- scale --employees 1000 --days 30</c>.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "review-package" && args[1] == "--out")
        {
            return ReviewPackage.Run(Path.GetFullPath(args[2]));
        }

        if (args.Length == 0 || args[0] != "scale")
        {
            Console.Error.WriteLine("usage: review-package --out DIR | scale [--employees N] [--days N] [--scenario ID] [--seed N] [--formats evtx-xml,zeek-tsv,syslog-file] [--keep]");
            return 2;
        }

        Dictionary<string, string> options = [];
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                options[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
            }
        }

        int employees = int.Parse(options.GetValueOrDefault("employees", "60"), CultureInfo.InvariantCulture);
        int days = int.Parse(options.GetValueOrDefault("days", "30"), CultureInfo.InvariantCulture);
        string scenario = options.GetValueOrDefault("scenario", ScenarioIds.RdpPasswordSpray);
        ulong seed = ulong.Parse(options.GetValueOrDefault("seed", "9"), CultureInfo.InvariantCulture);
        ImmutableArray<string> formats = [.. options.GetValueOrDefault("formats", "evtx-xml,zeek-tsv,syslog-file").Split(',', StringSplitOptions.RemoveEmptyEntries)];

        ContentCatalog catalog = BuiltInContent.Catalog;
        if (employees > catalog.Model.Parts.Blueprints[RunSpecification.BlueprintContentId].EmployeesMax)
        {
            // Larger than the Phase 1 blueprint allows: raise the limit in an in-memory copy of the pack. The built-in pack is not changed.
            catalog = Raise(employees);
        }

        string mode = options.GetValueOrDefault("mode", "full");
        if (mode is "engine" or "collector" or "writer" or "writer-provenance")
        {
            return Engine(catalog, employees, days, scenario, seed, mode, formats);
        }

        string root = Path.Combine(Path.GetTempPath(), "veyra-scale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            SimInstant start = RunGenerator.HeadquartersTimeZone(catalog.Model).ToUtc(new DateOnly(2026, 3, 2), TimeOnly.MinValue);
            var spec = new RunSpecification(seed, scenario, start, days, employees, 1);
            var request = new GenerateRequest(spec, "scale", ExportProfiles.Native, formats, "01SCALESCALESCALESCALE0000", DateTimeOffset.UtcNow, "bench", catalog);
            var watch = Stopwatch.StartNew();
            GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(root));
            watch.Stop();
            using var process = Process.GetCurrentProcess();
            long bytes = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            long records = run.Canonical.TotalRecords;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"employees\":{employees},\"days\":{days},\"scenario\":\"{scenario}\",\"records\":{records},\"seconds\":{watch.Elapsed.TotalSeconds:F1},\"recordsPerSecond\":{records / Math.Max(0.001, watch.Elapsed.TotalSeconds):F0},\"peakWorkingSetMB\":{process.PeakWorkingSet64 / 1048576},\"gcHeapPeakMB\":{GC.GetGCMemoryInfo().HeapSizeBytes / 1048576},\"diskMB\":{bytes / 1048576},\"validationErrors\":{run.Reports.Sum(r => r.Errors)},\"canonicalDigest\":\"{run.Canonical.CanonicalDigest}\"}}"));
            return run.Reports.Sum(r => r.Errors) == 0 ? 0 : 3;
        }
        finally
        {
            if (!options.ContainsKey("keep"))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Runs the simulation and sensors only: records go to a counting sink. This is the engine throughput of architecture §9.8.</summary>
    private static int Engine(ContentCatalog catalog, int employees, int days, string scenario, ulong seed, string mode, ImmutableArray<string> formats)
    {
        SimInstant start = RunGenerator.HeadquartersTimeZone(catalog.Model).ToUtc(new DateOnly(2026, 3, 2), TimeOnly.MinValue);
        var spec = new RunSpecification(seed, scenario, start, days, employees, 1);
        var sink = new CountingOutput();
        Veyra.Core.Telemetry.ISimulationOutput output = sink;
        if (mode == "collector")
        {
            output = new ValidationCollector(sink);
        }
        else if (mode is "writer" or "writer-provenance")
        {
            var options = new ExportOptions(ExportProfiles.Native, mode == "writer" ? [] : formats, RunGenerator.HeadquartersTimeZone(catalog.Model), spec.WindowStart, spec.WindowStart + TimeSpan.FromDays(days), WriteProvenance: mode == "writer-provenance");
            output = new RunOutputWriter(new NullStore(), options);
        }

        var watch = Stopwatch.StartNew();
        RunSummary summary = RunGenerator.Generate(spec, catalog.Model, output);
        watch.Stop();
        using var process = Process.GetCurrentProcess();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{{\"mode\":\"{mode}\",\"employees\":{employees},\"days\":{days},\"records\":{sink.Records},\"schedulerItems\":{summary.EngineItems},\"seconds\":{watch.Elapsed.TotalSeconds:F1},\"recordsPerSecond\":{sink.Records / Math.Max(0.001, watch.Elapsed.TotalSeconds):F0},\"itemsPerSecond\":{summary.EngineItems / Math.Max(0.001, watch.Elapsed.TotalSeconds):F0},\"peakWorkingSetMB\":{process.PeakWorkingSet64 / 1048576}}}"));
        return 0;
    }

    private sealed class NullStore : IOutputStore
    {
        public Stream Create(string relativePath) => Stream.Null;
    }

    private sealed class CountingOutput : Veyra.Core.Telemetry.ISimulationOutput
    {
        public long Records { get; private set; }

        public void DeclareSink(Veyra.Core.Telemetry.SinkInfo sink)
        {
        }

        public void Write(Veyra.Core.Telemetry.SinkInfo sink, Veyra.Core.Simulation.SequencedRecord<Veyra.Core.Telemetry.TelemetryRecord> record, Veyra.Core.Telemetry.ProvenanceEntry provenance) => Records++;

        public void Complete()
        {
        }
    }

    private static ContentCatalog Raise(int employees)
    {
        var source = new EmbeddedContentSource();
        var pack = new MemoryPack();
        foreach (ContentFileInfo file in source.ListFiles())
        {
            using Stream stream = source.OpenRead(file.RelativePath);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            byte[] bytes = memory.ToArray();
            if (file.RelativePath == "blueprints/small-business.yaml")
            {
                string text = Encoding.UTF8.GetString(bytes).Replace("max: 60 }", "max: " + employees.ToString(CultureInfo.InvariantCulture) + " }", StringComparison.Ordinal);
                bytes = new UTF8Encoding(false).GetBytes(text);
            }

            pack.Files[file.RelativePath] = bytes;
        }

        ContentLoadResult result = ContentLoader.Load(pack, "bench");
        return result.Catalog ?? throw new InvalidOperationException(string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
    }

    private sealed class MemoryPack : IContentSource
    {
        public SortedDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public string DisplayName => "memory";

        public IReadOnlyList<ContentFileInfo> ListFiles() => [.. Files.Select(f => new ContentFileInfo(f.Key, f.Value.Length))];

        public Stream OpenRead(string relativePath) => new MemoryStream(Files[relativePath]);
    }
}
