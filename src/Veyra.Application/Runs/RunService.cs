using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using Veyra.Content.Catalog;
using Veyra.Content.Locking;
using Veyra.Core.Scenarios;
using Veyra.Exporters;

namespace Veyra.Application.Runs;

/// <summary>Opens the output location of a run folder. Implemented in Infrastructure.</summary>
public interface IRunLocation
{
    /// <summary>Creates the run folder and returns a store rooted at it.</summary>
    /// <param name="folderName">The run folder name.</param>
    /// <returns>The store.</returns>
    IOutputStore Open(string folderName);
}

/// <summary>Everything needed to generate and write a run.</summary>
/// <param name="Specification">What to simulate.</param>
/// <param name="Name">Display name of the run.</param>
/// <param name="Profile">Export profile.</param>
/// <param name="Formats">Export formats.</param>
/// <param name="RunId">Run identifier (a ULID); metadata only, never influences output.</param>
/// <param name="CreatedAt">Wall-clock creation time; metadata only.</param>
/// <param name="VeyraVersion">Version string recorded in the manifest.</param>
public sealed record GenerateRequest(RunSpecification Specification, string Name, string Profile, ImmutableArray<string> Formats, string RunId, DateTimeOffset CreatedAt, string VeyraVersion);

/// <summary>The result of writing a run.</summary>
/// <param name="RunId">Run identifier.</param>
/// <param name="FolderName">Run folder name.</param>
/// <param name="Summary">Ground truth and statistics.</param>
/// <param name="Canonical">Canonical dataset manifest.</param>
/// <param name="Reports">Validation reports.</param>
/// <param name="SpecDigest">Digest of <c>spec.json</c>.</param>
/// <param name="DeterminismKey">The determinism key.</param>
/// <param name="ElapsedSeconds">Generation time in seconds.</param>
public sealed record GeneratedRun(string RunId, string FolderName, RunSummary Summary, CanonicalManifest Canonical, ImmutableArray<ValidationReport> Reports, string SpecDigest, string DeterminismKey, double ElapsedSeconds);

/// <summary>Generates a run into a run folder: telemetry, exports, learner and instructor material, validation.</summary>
public static class RunService
{
    /// <summary>The generator epoch recorded in manifests; part of the determinism key.</summary>
    public const int GeneratorEpoch = 1;

    private static readonly JsonWriterOptions _json = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Computes the digest of the normalized specification and the determinism key without generating anything.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The spec digest and determinism key, as <c>sha256:</c> strings.</returns>
    public static (string SpecDigest, string DeterminismKey) Keys(GenerateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = Normalize(request);
        string spec = Digest(SpecJson(request));
        string lockDigest = Digest(ContentLockJson(request));
        string key = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{GeneratorEpoch}|{lockDigest}|{spec}"))));
        return (spec, key);
    }

    /// <summary>Builds the run folder name.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The folder name.</returns>
    public static string FolderName(GenerateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string shortId = request.RunId.Length >= 6 ? request.RunId[^6..].ToLowerInvariant() : request.RunId.ToLowerInvariant();
        return string.Create(CultureInfo.InvariantCulture, $"{request.CreatedAt.LocalDateTime:yyyyMMdd-HHmm}-{RunSpecification.BlueprintId}-{request.Specification.ScenarioId}-{shortId}");
    }

    /// <summary>Generates the run and writes it.</summary>
    /// <param name="request">The request.</param>
    /// <param name="location">Where run folders live.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The generated run.</returns>
    public static GeneratedRun Generate(GenerateRequest request, IRunLocation location, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(location);
        request = Normalize(request);
        var watch = Stopwatch.StartNew();
        string folder = FolderName(request);
        IOutputStore store = location.Open(folder);
        RunSpecification spec = request.Specification;
        (string specDigest, string key) = Keys(request);

        var options = new ExportOptions(request.Profile, request.Formats, RunGenerator.HeadquartersTimeZone(BuiltInContent.Model), spec.WindowStart, spec.WindowStart + TimeSpan.FromDays(spec.Days), WriteProvenance: true);
        var writer = new RunOutputWriter(store, options);
        var collector = new ValidationCollector(writer);
        RunSummary summary = RunGenerator.Generate(spec, BuiltInContent.Model, collector, cancellation);
        CanonicalManifest canonical = writer.Manifest;
        ImmutableArray<ValidationReport> reports = collector.BuildReports(summary);

        WriteBytes(store, "spec.json", SpecJson(request));
        WriteBytes(store, "content.lock.json", ContentLockJson(request));
        WriteBytes(store, "SYNTHETIC-DATA-NOTICE.txt", Encoding.UTF8.GetBytes(Notice()));
        foreach (ValidationReport report in reports)
        {
            WriteBytes(store, "validation/" + report.Name + ".json", ReportJson(report));
        }

        string timeZoneName = "America/Chicago";
        WriteBytes(store, "learner/briefing.md", Encoding.UTF8.GetBytes(ScenarioContent.Briefing(summary, timeZoneName)));
        ImmutableArray<QuestionItem> questions = ScenarioContent.Questions(summary);
        WriteBytes(store, "learner/questions.json", Build(j =>
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.questions/1");
            j.WriteStartArray("questions");
            foreach (QuestionItem q in questions)
            {
                j.WriteStartObject();
                j.WriteString("id", q.Id);
                j.WriteString("text", q.Text);
                j.WriteEndObject();
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }));
        WriteBytes(store, "instructor/answer-key.json", AnswerKeyJson(summary, questions, collector.Evidence));
        WriteBytes(store, "instructor/timeline.md", Encoding.UTF8.GetBytes(Timeline(summary)));
        WriteBytes(store, "instructor/misconfigurations.json", Build(j =>
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.misconfigurations/1");
            j.WriteStartArray("items");
            foreach ((string id, string description) in ScenarioContent.Misconfigurations(spec.ScenarioId))
            {
                j.WriteStartObject();
                j.WriteString("id", id);
                j.WriteString("description", description);
                j.WriteEndObject();
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }));

        double elapsed = Math.Round(watch.Elapsed.TotalSeconds, 1);
        WriteBytes(store, "run.json", Build(j => WriteManifest(j, request, summary, canonical, reports, specDigest, key, collector.RecordsPerSource, elapsed)));
        return new GeneratedRun(request.RunId, folder, summary, canonical, reports, specDigest, key, elapsed);
    }

    private static void WriteManifest(Utf8JsonWriter j, GenerateRequest request, RunSummary summary, CanonicalManifest canonical, ImmutableArray<ValidationReport> reports, string specDigest, string key, IReadOnlyDictionary<string, long> perSource, double elapsed)
    {
        int errors = 0;
        int warnings = 0;
        foreach (ValidationReport r in reports)
        {
            errors += r.Errors;
            warnings += r.Warnings;
        }

        j.WriteStartObject();
        j.WriteString("format", "veyra.run/1");
        j.WriteString("runId", request.RunId);
        j.WriteString("name", request.Name);
        j.WriteString("status", "Completed");
        j.WriteString("createdAt", request.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        j.WriteString("veyraVersion", request.VeyraVersion);
        j.WriteNumber("generatorEpoch", GeneratorEpoch);
        j.WriteString("blueprint", RunSpecification.BlueprintId);
        j.WriteString("scenario", request.Specification.ScenarioId);
        j.WriteStartObject("digests");
        j.WriteString("spec", specDigest);
        j.WriteString("contentLock", Digest(ContentLockJson(request)));
        j.WriteString("canonical", "sha256:" + canonical.CanonicalDigest);
        j.WriteEndObject();
        j.WriteString("determinismKey", key);
        j.WriteStartObject("statistics");
        j.WriteNumber("simulatedDays", request.Specification.Days);
        j.WriteNumber("warmUpDays", request.Specification.WarmUpDays);
        j.WriteNumber("people", request.Specification.Employees);
        j.WriteNumber("engineItems", summary.EngineItems);
        j.WriteNumber("totalRecords", canonical.TotalRecords);
        j.WriteStartObject("records");
        List<string> sources = [.. perSource.Keys];
        sources.Sort(StringComparer.Ordinal);
        foreach (string source in sources)
        {
            j.WriteNumber(source, perSource[source]);
        }

        j.WriteEndObject();
        j.WriteNumber("elapsedSeconds", elapsed);
        j.WriteEndObject();
        j.WriteStartObject("validation");
        j.WriteNumber("errors", errors);
        j.WriteNumber("warnings", warnings);
        j.WriteEndObject();
        j.WriteStartArray("outputs");
        foreach (string format in request.Formats)
        {
            j.WriteStringValue("exports/" + request.Profile + "/" + format);
        }

        j.WriteEndArray();
        j.WriteBoolean("learnerSafe", request.Profile != ExportProfiles.Instructor);
        j.WriteEndObject();
    }

    /// <summary>Fills defaults into the specification so that the stored specification is complete (content packs §8).</summary>
    private static GenerateRequest Normalize(GenerateRequest request)
        => request.Specification.PostureId is null ? request with { Specification = request.Specification with { PostureId = RunGenerator.DefaultSensorPosture(BuiltInContent.Model) } } : request;

    private static byte[] SpecJson(GenerateRequest request) => Build(j =>
    {
        RunSpecification s = request.Specification;
        j.WriteStartObject();
        j.WriteString("format", "veyra.spec/1");
        j.WriteNumber("seed", s.Seed);
        j.WriteStartObject("blueprint");
        j.WriteString("id", "veyra.core/" + RunSpecification.BlueprintId);
        j.WriteStartObject("parameters");
        j.WriteNumber("employees", s.Employees);
        j.WriteString("headquartersTimeZone", "America/Chicago");
        j.WriteString("locale", "en-US");
        j.WriteEndObject();
        j.WriteEndObject();
        j.WriteStartArray("scenarios");
        j.WriteStartObject();
        j.WriteString("id", "veyra.core/" + s.ScenarioId);
        j.WriteEndObject();
        j.WriteEndArray();
        j.WriteStartObject("window");
        j.WriteString("start", s.WindowStart.ToString());
        j.WriteNumber("days", s.Days);
        j.WriteNumber("warmUpDays", s.WarmUpDays);
        j.WriteEndObject();
        j.WriteString("sensorPosture", s.PostureId);
        j.WriteString("noise", "realistic");
        j.WriteStartArray("exports");
        j.WriteStartObject();
        j.WriteString("profile", request.Profile);
        j.WriteStartArray("formats");
        foreach (string format in request.Formats)
        {
            j.WriteStringValue(format);
        }

        j.WriteEndArray();
        j.WriteEndObject();
        j.WriteEndArray();
        j.WriteEndObject();
    });

    private static byte[] ContentLockJson(GenerateRequest request)
    {
        ContentCatalog catalog = BuiltInContent.Catalog;
        var contentLock = new ContentLock(
            ContentLock.ExpectedFormat,
            ContentLock.ExpectedApiVersion,
            [new ContentLockPack(catalog.PackId, catalog.Version, catalog.Digest, catalog.Source)],
            new ContentLockItems("veyra.core/" + RunSpecification.BlueprintId, ["veyra.core/" + request.Specification.ScenarioId], "builtin/mixed-by-role"));
        return contentLock.ToUtf8JsonBytes();
    }

    private static byte[] ReportJson(ValidationReport report) => Build(j =>
    {
        j.WriteStartObject();
        j.WriteString("format", "veyra.validation/1");
        j.WriteString("report", report.Name);
        j.WriteString("status", report.Errors == 0 ? "passed" : "failed");
        j.WriteNumber("errors", report.Errors);
        j.WriteNumber("warnings", report.Warnings);
        j.WriteStartArray("checks");
        foreach (CheckResult c in report.Checks)
        {
            j.WriteStartObject();
            j.WriteString("id", c.Id);
            j.WriteString("description", c.Description);
            j.WriteString("severity", c.Severity);
            j.WriteBoolean("passed", c.Passed);
            j.WriteNumber("count", c.Count);
            j.WriteString("detail", c.Detail);
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteEndObject();
    });

    private static byte[] AnswerKeyJson(RunSummary summary, ImmutableArray<QuestionItem> questions, ImmutableArray<StepEvidence> evidence) => Build(j =>
    {
        j.WriteStartObject();
        j.WriteString("format", "veyra.answerkey/1");
        j.WriteString("scenario", summary.Specification.ScenarioId);
        j.WriteString("title", ScenarioContent.Title(summary.Specification.ScenarioId));
        j.WriteStartObject("facts");
        foreach (ScenarioFact fact in summary.Facts)
        {
            j.WriteString(fact.Key, fact.Value);
        }

        j.WriteEndObject();
        j.WriteStartArray("questions");
        foreach (QuestionItem q in questions)
        {
            j.WriteStartObject();
            j.WriteString("id", q.Id);
            j.WriteString("answer", q.Answer);
            j.WriteStartArray("evidence");
            foreach (string step in q.EvidenceSteps)
            {
                foreach (StepEvidence e in evidence)
                {
                    if (e.StepId == step)
                    {
                        j.WriteStartObject();
                        j.WriteString("step", e.StepId);
                        j.WriteString("firstRecord", e.FirstRecord);
                        j.WriteString("lastRecord", e.LastRecord);
                        j.WriteNumber("records", e.Count);
                        j.WriteEndObject();
                    }
                }
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteEndObject();
    });

    private static string Timeline(RunSummary summary)
    {
        StringBuilder text = new();
        text.Append("# Timeline: ").Append(ScenarioContent.Title(summary.Specification.ScenarioId)).Append("\n\n");
        text.Append(ScenarioContent.Summary(summary.Specification.ScenarioId)).Append("\n\n| Fact | Value |\n|---|---|\n");
        foreach (ScenarioFact fact in summary.Facts)
        {
            text.Append("| ").Append(fact.Key).Append(" | ").Append(fact.Value).Append(" |\n");
        }

        return text.ToString();
    }

    private static string Notice() =>
        "SYNTHETIC DATA NOTICE\n\n"
        + "Everything in this folder was generated by Veyra for defensive security training.\n"
        + "The organization, people, hosts, accounts and events are fictional. IP addresses are private or\n"
        + "reserved documentation addresses (RFC 5737, RFC 2544). No real credentials, malware or exploit code is\n"
        + "included, and nothing here should be executed. Do not present this data as real.\n";

    private static byte[] Build(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter j = new(stream, _json))
        {
            write(j);
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    private static void WriteBytes(IOutputStore store, string path, byte[] bytes)
    {
        using Stream stream = store.Create(path);
        stream.Write(bytes);
    }

    private static string Digest(byte[] bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
}
