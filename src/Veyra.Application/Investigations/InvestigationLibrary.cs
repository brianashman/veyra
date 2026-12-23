using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Veyra.Application.Runs;
using Veyra.Content.Catalog;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Core.Time;

namespace Veyra.Application.Investigations;

/// <summary>Parameters for generating an investigation.</summary>
/// <param name="ScenarioId">Scenario identifier without the <c>veyra.core/</c> prefix.</param>
/// <param name="Seed">Deterministic root seed.</param>
/// <param name="Days">Number of exported days.</param>
/// <param name="Employees">Number of employees.</param>
/// <param name="WarmUpDays">Simulated warm-up days discarded from output.</param>
/// <param name="FirstDay">First day of the exported window; defaults to 2026-03-02.</param>
public sealed record InvestigationRequest(
    string ScenarioId,
    ulong Seed,
    int Days,
    int Employees,
    int WarmUpDays = 1,
    DateOnly? FirstDay = null)
{
    /// <summary>Gets a value indicating whether people have habits in the background activity. Off by default.</summary>
    public bool NaturalDays { get; init; }

    /// <summary>
    /// Gets the sensor posture identifier without the <c>veyra.core/</c> prefix, which decides what gets recorded.
    /// Null uses the blueprint's default.
    /// </summary>
    public string? SensorPosture { get; init; }
}

/// <summary>An option for a single-choice investigation question.</summary>
/// <param name="Id">Option identifier.</param>
/// <param name="Text">Option display text.</param>
public sealed record InvestigationOption(string Id, string Text);

/// <summary>A question and its resolved answer for an investigation.</summary>
/// <param name="Id">Question identifier.</param>
/// <param name="Prompt">Question prompt.</param>
/// <param name="AnswerType">Answer type.</param>
/// <param name="Options">Available options.</param>
/// <param name="Hints">Hints ordered by level.</param>
/// <param name="Answer">Resolved answer value.</param>
/// <param name="Explanation">Answer explanation.</param>
/// <param name="EvidenceRecordIds">Evidence record identifiers.</param>
public sealed record InvestigationQuestion(
    string Id,
    string Prompt,
    string AnswerType,
    ImmutableArray<InvestigationOption> Options,
    ImmutableArray<string> Hints,
    string Answer,
    string Explanation,
    ImmutableArray<string> EvidenceRecordIds);

/// <summary>A named field of a telemetry record.</summary>
/// <param name="Name">Field name.</param>
/// <param name="Value">Field value formatted with the invariant culture.</param>
public sealed record InvestigationField(string Name, string Value);

/// <summary>A normalized telemetry record without provenance metadata.</summary>
/// <param name="Id">Record identifier.</param>
/// <param name="Time">Record timestamp in ISO 8601 UTC format.</param>
/// <param name="Source">Source schema identifier.</param>
/// <param name="Host">Host or appliance that wrote the sink.</param>
/// <param name="EventId">Windows event ID, or 0 for non-Windows records.</param>
/// <param name="Fields">Normalized record fields.</param>
public sealed record InvestigationRecord(
    string Id,
    string Time,
    string Source,
    string Host,
    int EventId,
    ImmutableArray<InvestigationField> Fields);

/// <summary>A timeline step from a generated investigation scenario.</summary>
/// <param name="Id">Step identifier.</param>
/// <param name="Label">Ground-truth label (Benign, BenignSuspicious or Malicious).</param>
/// <param name="Start">Start of the step (UTC, ISO 8601).</param>
/// <param name="End">End of the step (UTC, ISO 8601).</param>
/// <param name="Outcome">Outcome name, or <c>skipped</c>.</param>
/// <param name="Attack">ATT&amp;CK technique identifiers.</param>
public sealed record InvestigationStep(
    string Id,
    string Label,
    string Start,
    string End,
    string Outcome,
    ImmutableArray<string> Attack);

/// <summary>A generated investigation bundle without record-level provenance.</summary>
/// <param name="Briefing">Learner briefing text.</param>
/// <param name="Organization">Generated organization name.</param>
/// <param name="DnsDomain">Generated Active Directory DNS domain.</param>
/// <param name="TimeZone">Headquarters time zone identifier.</param>
/// <param name="WindowStart">Exported window start timestamp in ISO 8601 UTC format.</param>
/// <param name="Days">Number of exported days.</param>
/// <param name="Summary">Scenario summary.</param>
/// <param name="Background">Instructor background.</param>
/// <param name="Objectives">Learning objectives.</param>
/// <param name="Questions">Investigation questions with resolved answers.</param>
/// <param name="Records">Normalized telemetry records ordered by time then id.</param>
public sealed record Investigation(
    string Briefing,
    string Organization,
    string DnsDomain,
    string TimeZone,
    string WindowStart,
    int Days,
    string Summary,
    string Background,
    ImmutableArray<string> Objectives,
    ImmutableArray<InvestigationQuestion> Questions,
    ImmutableArray<InvestigationRecord> Records)
{
    /// <summary>Gets identifiers of records whose provenance label is <see cref="CausalLabel.Malicious"/>.</summary>
    public ImmutableArray<string> MaliciousRecordIds { get; init; } = [];

    /// <summary>Gets identifiers of records whose provenance label is <see cref="CausalLabel.BenignSuspicious"/>.</summary>
    public ImmutableArray<string> SuspiciousRecordIds { get; init; } = [];

    /// <summary>Gets the scenario timeline steps.</summary>
    public ImmutableArray<InvestigationStep> Steps { get; init; } = [];
}

/// <summary>Public entry point for listing scenarios and generating investigations.</summary>
public static class InvestigationLibrary
{
    private static readonly DateOnly _defaultFirstDay = new(2026, 3, 2);

    /// <summary>Lists the built-in scenarios in <see cref="ScenarioIds.All"/> order.</summary>
    /// <returns>The available scenario listings.</returns>
    public static ImmutableArray<ScenarioListing> ListScenarios() => BuiltInContent.Model.ListScenarios();

    /// <summary>Generates an investigation for the given request.</summary>
    /// <param name="request">Generation parameters.</param>
    /// <param name="cancellation">Cancellation token.</param>
    /// <returns>The generated investigation.</returns>
    public static Investigation Generate(InvestigationRequest request, CancellationToken cancellation = default) =>
        Generate(BuiltInContent.Catalog, request, cancellation);

    internal static Investigation Generate(ContentCatalog catalog, InvestigationRequest request, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(request);

        ContentModel model = catalog.Model;
        TimeZoneRules timeZone = RunGenerator.HeadquartersTimeZone(model);
        DateOnly firstDay = request.FirstDay ?? _defaultFirstDay;
        SimInstant windowStart = timeZone.ToUtc(firstDay, TimeOnly.MinValue);
        string postureId = request.SensorPosture is { } posture
            ? "veyra.core/" + posture
            : RunGenerator.DefaultSensorPosture(model);

        var specification = new RunSpecification(
            Seed: request.Seed,
            ScenarioId: request.ScenarioId,
            WindowStart: windowStart,
            Days: request.Days,
            Employees: request.Employees,
            WarmUpDays: request.WarmUpDays,
            PostureId: postureId)
        {
            NaturalDays = request.NaturalDays,
        };

        var collector = new RecordCollector();
        RunSummary summary = RunGenerator.Generate(specification, model, collector, cancellation);
        ScenarioReport report = summary.Scenario;

        var answersByRef = report.Answers.ToDictionary(a => a.Ref, StringComparer.Ordinal);
        ImmutableArray<InvestigationOption> misconfigurationOptions =
        [
            .. catalog.Misconfigurations.Select(m => new InvestigationOption(m.Id, m.Description ?? string.Empty))
        ];

        ImmutableArray<InvestigationQuestion>.Builder questions = ImmutableArray.CreateBuilder<InvestigationQuestion>(report.Questions.Length);
        foreach (QuestionReport q in report.Questions)
        {
            ResolvedAnswer? answer = answersByRef.GetValueOrDefault(q.Ref);
            ImmutableArray<InvestigationOption> options = string.Equals(q.AnswerType, "misconfiguration", StringComparison.Ordinal)
                ? misconfigurationOptions
                : [.. q.Options.Select(o => new InvestigationOption(o.Key, o.Value ?? string.Empty))];

            ImmutableArray<string> hints =
            [
                .. q.Hints.OrderBy(h => h.Level).Select(h => h.Text ?? string.Empty)
            ];

            questions.Add(new InvestigationQuestion(
                Id: q.Id,
                Prompt: q.Prompt,
                AnswerType: q.AnswerType,
                Options: options,
                Hints: hints,
                Answer: answer?.Value ?? string.Empty,
                Explanation: answer?.Explanation ?? string.Empty,
                EvidenceRecordIds: answer is { Records.IsDefault: false } ? answer.Records : []));
        }

        ImmutableArray<InvestigationRecord> records =
        [
            .. collector.Records
                .OrderBy(r => r.Time, StringComparer.Ordinal)
                .ThenBy(r => r.Id, StringComparer.Ordinal)
        ];

        return new Investigation(
            Briefing: report.Briefing,
            Organization: summary.Organization,
            DnsDomain: summary.DnsDomain,
            TimeZone: timeZone.Id.Value,
            WindowStart: FormatInstant(windowStart),
            Days: request.Days,
            Summary: report.Summary,
            Background: report.Background,
            Objectives: report.Objectives,
            Questions: questions.ToImmutable(),
            Records: records)
        {
            MaliciousRecordIds = [.. collector.MaliciousRecordIds],
            SuspiciousRecordIds = [.. collector.SuspiciousRecordIds],
            Steps = [.. report.Steps.Select(s => new InvestigationStep(s.Id, s.Label, s.Start, s.End, s.Outcome, s.Attack))],
        };
    }

    private static string FormatInstant(SimInstant instant) =>
        instant.ToDateTimeUtc().ToString("O", CultureInfo.InvariantCulture);

    private static string FormatInt(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Text(string? value) => value ?? string.Empty;

    private sealed class RecordCollector : ISimulationOutput
    {
        public List<InvestigationRecord> Records { get; } = [];

        public List<string> MaliciousRecordIds { get; } = [];

        public List<string> SuspiciousRecordIds { get; } = [];

        public void DeclareSink(SinkInfo sink)
        {
        }

        public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
        {
            string id = record.Id.ToString();
            if (provenance.Label == CausalLabel.Malicious)
            {
                MaliciousRecordIds.Add(id);
            }
            else if (provenance.Label == CausalLabel.BenignSuspicious)
            {
                SuspiciousRecordIds.Add(id);
            }
            string time = FormatInstant(record.Record.Timestamp);
            string source = record.Record.Source;
            string host = sink.Host;

            switch (record.Record)
            {
                case WindowsEventRecord win:
                    {
                        ImmutableArray<InvestigationField>.Builder fields = ImmutableArray.CreateBuilder<InvestigationField>(win.Data.Length);
                        foreach (KeyValuePair<string, string> pair in win.Data)
                        {
                            fields.Add(new InvestigationField(pair.Key, Text(pair.Value)));
                        }

                        Records.Add(new InvestigationRecord(id, time, source, host, win.EventId, fields.ToImmutable()));
                        break;
                    }

                case ZeekDnsRecord dns:
                    {
                        ImmutableArray<InvestigationField> fields =
                        [
                            new("id.orig_h", Text(dns.OrigHost)),
                            new("id.orig_p", FormatInt(dns.OrigPort)),
                            new("id.resp_h", Text(dns.RespHost)),
                            new("query", Text(dns.Query)),
                            new("qtype_name", Text(dns.QTypeName)),
                            new("rcode_name", Text(dns.RCodeName)),
                            new("answers", dns.Answers.IsDefaultOrEmpty ? string.Empty : string.Join(", ", dns.Answers)),
                            new("uid", Text(dns.Uid)),
                        ];

                        Records.Add(new InvestigationRecord(id, time, source, host, 0, fields));
                        break;
                    }

                case FirewallLogRecord fw:
                    {
                        ImmutableArray<InvestigationField> fields =
                        [
                            new("action", Text(fw.Action)),
                            new("direction", Text(fw.Direction)),
                            new("interface", Text(fw.Interface)),
                            new("protocol", Text(fw.ProtocolName)),
                            new("sourceAddress", Text(fw.SourceIp)),
                            new("sourcePort", FormatInt(fw.SourcePort)),
                            new("destinationAddress", Text(fw.DestinationIp)),
                            new("destinationPort", FormatInt(fw.DestinationPort)),
                            new("rule", FormatInt(fw.RuleNumber)),
                            new("tcpFlags", Text(fw.TcpFlags)),
                        ];

                        Records.Add(new InvestigationRecord(id, time, source, host, 0, fields));
                        break;
                    }

                default:
                    {
                        Records.Add(new InvestigationRecord(id, time, source, host, 0, []));
                        break;
                    }
            }
        }

        public void Complete()
        {
        }
    }
}
