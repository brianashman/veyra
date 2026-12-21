using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Veyra.Content.Catalog;
using Veyra.Core.Scenarios;
using Veyra.Exporters;

namespace Veyra.Application.Runs;

/// <summary>Writes the learner and instructor documents of a run from the scenario report and the content pack's templates.</summary>
internal static class RunDocuments
{
    private const string TemplateSet = "veyra.core/run-documents";

    private static readonly string[] _sources = ["windows.security", "windows.sysmon", "windows.terminalservices", "windows.system", "dns.zeek", "firewall.pfsense"];

    public static void Write(IOutputStore store, GenerateRequest request, RunSummary summary, string timeZoneName, Func<Action<Utf8JsonWriter>, byte[]> json)
    {
        ScenarioReport report = summary.Scenario;
        ContentCatalog catalog = BuiltInContent.Catalog;

        // Learner material: briefing, objectives, questions and hints. Never answers or ground truth.
        Dictionary<string, object?> learner = new(StringComparer.Ordinal)
        {
            ["organization"] = summary.Organization,
            ["dnsDomain"] = summary.DnsDomain,
            ["employees"] = summary.Specification.Employees.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["days"] = summary.Specification.Days.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["windowStart"] = summary.Specification.WindowStart.ToString(),
            ["timeZone"] = timeZoneName,
            ["scenarioBriefing"] = report.Briefing,
            ["objectives"] = report.Objectives.Select(o => (object?)o).ToList(),
            ["sources"] = _sources.Select(s => (object?)s).ToList(),
        };
        Put(store, "learner/briefing.md", Encoding.UTF8.GetBytes(catalog.Model.RenderTemplate(TemplateSet, "learner-briefing", learner)));
        Put(store, "learner/questions.json", json(j =>
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.questions/1");
            j.WriteStartArray("questions");
            foreach (QuestionReport q in report.Questions)
            {
                j.WriteStartObject();
                j.WriteString("id", q.Id);
                j.WriteString("prompt", q.Prompt);
                j.WriteString("type", q.AnswerType);
                if (!q.Options.IsEmpty)
                {
                    j.WriteStartArray("options");
                    foreach (ScenarioFact option in q.Options)
                    {
                        j.WriteStartObject();
                        j.WriteString("id", option.Key);
                        j.WriteString("text", option.Value);
                        j.WriteEndObject();
                    }

                    j.WriteEndArray();
                }

                if (!q.Hints.IsEmpty)
                {
                    j.WriteStartArray("hints");
                    foreach (HintReport hint in q.Hints)
                    {
                        j.WriteStartObject();
                        j.WriteNumber("level", hint.Level);
                        j.WriteString("text", hint.Text);
                        j.WriteEndObject();
                    }

                    j.WriteEndArray();
                }

                j.WriteEndObject();
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }));

        // Instructor material.
        Put(store, "instructor/answer-key.json", json(j => AnswerKey(j, report)));
        Dictionary<string, object?> instructor = new(StringComparer.Ordinal)
        {
            ["scenarioTitle"] = report.Title,
            ["scenarioSummary"] = report.Summary,
            ["background"] = report.Background,
            ["facts"] = report.Facts.Select(f => (object?)new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = f.Key, ["value"] = f.Value }).ToList(),
            ["steps"] = report.Steps.Select(s => (object?)new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = s.Id, ["activity"] = s.Activity, ["label"] = s.Label, ["start"] = s.Start, ["end"] = s.End, ["outcome"] = s.Outcome, ["attack"] = string.Join(", ", s.Attack) }).ToList(),
            ["notes"] = report.InstructorNotes,
        };
        Put(store, "instructor/timeline.md", Encoding.UTF8.GetBytes(catalog.Model.RenderTemplate(TemplateSet, "instructor-timeline", instructor)));
        Put(store, "instructor/misconfigurations.json", json(j =>
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.misconfigurations/1");
            j.WriteStartArray("items");
            foreach (string id in report.Misconfigurations)
            {
                MisconfigurationKind? kind = catalog.Misconfigurations.FirstOrDefault(m => m.Id == id);
                j.WriteStartObject();
                j.WriteString("id", id);
                j.WriteString("severity", kind?.Severity ?? string.Empty);
                j.WriteString("description", kind?.Description ?? string.Empty);
                j.WriteString("evidence", kind?.Evidence ?? string.Empty);
                j.WriteString("remediation", kind?.Remediation ?? string.Empty);
                j.WriteEndObject();
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }));
        _ = request;
    }

    private static void AnswerKey(Utf8JsonWriter j, ScenarioReport report)
    {
        j.WriteStartObject();
        j.WriteString("format", "veyra.answerkey/1");
        j.WriteString("scenario", report.Id);
        j.WriteString("title", report.Title);
        j.WriteString("posture", report.Posture);
        j.WriteNumber("effectiveDifficulty", report.EffectiveDifficulty);
        j.WriteStartObject("facts");
        foreach (ScenarioFact fact in report.Facts)
        {
            j.WriteString(fact.Key, fact.Value);
        }

        j.WriteEndObject();
        j.WriteStartArray("answers");
        foreach (ResolvedAnswer answer in report.Answers)
        {
            j.WriteStartObject();
            j.WriteString("ref", answer.Ref);
            j.WriteString("type", answer.Type);
            j.WriteString("value", answer.Value);
            j.WriteString("explanation", answer.Explanation);
            j.WriteStartArray("records");
            foreach (string record in answer.Records)
            {
                j.WriteStringValue(record);
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteStartArray("questions");
        foreach (QuestionReport q in report.Questions)
        {
            j.WriteStartObject();
            j.WriteString("id", q.Id);
            j.WriteString("ref", q.Ref);
            j.WriteString("answer", report.Answers.FirstOrDefault(a => a.Ref == q.Ref)?.Value ?? string.Empty);
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteStartArray("timeline");
        foreach (StepReport step in report.Steps)
        {
            j.WriteStartObject();
            j.WriteString("id", step.Id);
            j.WriteString("activity", step.Activity);
            j.WriteString("label", step.Label);
            j.WriteString("start", step.Start);
            j.WriteString("end", step.End);
            j.WriteString("outcome", step.Outcome);
            j.WriteStartArray("attack");
            foreach (string technique in step.Attack)
            {
                j.WriteStringValue(technique);
            }

            j.WriteEndArray();
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteStartArray("expectations");
        foreach (ExpectationResult e in report.Expectations)
        {
            j.WriteStartObject();
            j.WriteString("id", e.Id);
            j.WriteString("step", e.Step);
            j.WriteString("source", e.Source);
            j.WriteString("status", e.Status.ToString());
            j.WriteNumber("count", e.Count);
            j.WriteString("constraint", e.Constraint);
            j.WriteString("firstRecord", e.FirstRecord);
            j.WriteString("lastRecord", e.LastRecord);
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteStartArray("detections");
        foreach (DetectionResult d in report.Detections)
        {
            j.WriteStartObject();
            j.WriteString("id", d.Id);
            j.WriteString("title", d.Title);
            j.WriteNumber("hits", d.Hits);
            j.WriteString("expected", d.Constraint);
            j.WriteBoolean("observable", d.Observable);
            j.WriteBoolean("passed", d.Passed);
            j.WriteEndObject();
        }

        j.WriteEndArray();
        j.WriteString("instructorNotes", report.InstructorNotes);
        j.WriteEndObject();
    }

    private static void Put(IOutputStore store, string path, byte[] bytes)
    {
        using System.IO.Stream stream = store.Create(path);
        stream.Write(bytes);
    }
}
