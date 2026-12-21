using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Veyra.Content.Compile;
using Veyra.Content.Model;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Content.Catalog;

public static partial class ContentLoader
{
    internal sealed partial class Compiled
    {
        private readonly List<ScenarioDraft> _scenarios = [];
        private readonly Dictionary<string, List<QuestionTemplate>> _questions = new(StringComparer.Ordinal);

        public bool TryDispatchPhase2(Session session, KindReader r, string kind, string id, ContentNode spec, ContentNode root)
        {
            _ = session;
            switch (kind)
            {
                case "Scenario":
                    CompileScenario(r, id, root, spec);
                    return true;
                case "QuestionSet":
                    CompileQuestions(r, spec);
                    return true;
                case "PlatformProfile":
                    if (RuntimeKindCompilers.Platform(r, id, spec) is { } platform)
                    {
                        Add(PlatformProfiles, id, platform, r, root);
                    }

                    return true;
                case "SensorProfile":
                    if (RuntimeKindCompilers.Sensor(r, id, spec) is { } sensor)
                    {
                        Add(SensorProfiles, id, sensor, r, root);
                    }

                    return true;
                case "SensorPosture":
                    if (RuntimeKindCompilers.Posture(r, id, root, spec) is { } posture)
                    {
                        Add(SensorPostures, id, posture, r, root);
                    }

                    return true;
                case "BehaviorProfile":
                    if (RuntimeKindCompilers.Behavior(r, id, spec) is { } behavior)
                    {
                        Add(BehaviorProfiles, id, behavior, r, root);
                    }

                    return true;
                case "EnvironmentBlueprint":
                    if (RuntimeKindCompilers.Blueprint(r, id, root, spec) is { } blueprint)
                    {
                        Add(Blueprints, id, blueprint, r, root);
                    }

                    return true;
                default:
                    return false;
            }
        }

        public void Link(List<Diagnostic> diagnostics)
        {
            LinkRuntime(diagnostics);
            HashSet<string> misconfigurationIds = [];
            foreach (MisconfigurationKind kind in Misconfigurations)
            {
                misconfigurationIds.Add(kind.Id);
            }

            foreach (ScenarioDraft scenario in _scenarios)
            {
                foreach (string misconfiguration in scenario.Misconfigurations)
                {
                    if (!misconfigurationIds.Contains(misconfiguration))
                    {
                        diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.ReferenceNotFound, "Unknown misconfiguration: " + misconfiguration, new DiagnosticLocation(File: scenario.File)));
                    }
                }

                if (!_questions.ContainsKey(scenario.Id))
                {
                    diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.ReferenceNotFound, "No question set for " + scenario.Id, new DiagnosticLocation(File: scenario.File)));
                }
            }
        }

        public ContentModelParts BuildParts()
        {
            ImmutableDictionary<string, Veyra.Core.Randomness.WeightedTable>.Builder weighted = ImmutableDictionary.CreateBuilder<string, Veyra.Core.Randomness.WeightedTable>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, Veyra.Core.Randomness.WeightedTable> pair in WeightedTables)
            {
                weighted[pair.Key] = pair.Value;
            }

            return new ContentModelParts
            {
                TimeZones = TimeZones.ToImmutableDictionary(StringComparer.Ordinal),
                Holidays = Holidays.ToImmutableDictionary(StringComparer.Ordinal),
                OsCatalogs = OsCatalogs.ToImmutableDictionary(StringComparer.Ordinal),
                AttackCatalogs = AttackCatalogs.ToImmutableDictionary(StringComparer.Ordinal),
                ActivityProfiles = ActivityProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                Grammars = Grammars.ToImmutableDictionary(StringComparer.Ordinal),
                SensorProfiles = SensorProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                SensorPostures = SensorPostures.ToImmutableDictionary(StringComparer.Ordinal),
                PlatformProfiles = PlatformProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                BehaviorProfiles = BehaviorProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                Blueprints = Blueprints.ToImmutableDictionary(StringComparer.Ordinal),
                TemplateSets = TemplateSets.ToImmutableDictionary(StringComparer.Ordinal),
                Datasets = new DatasetTables(weighted.ToImmutable(), Lists.ToImmutableDictionary(StringComparer.Ordinal)),
            };
        }

        public IEnumerable<ScenarioDescription> ScenarioDescriptions()
        {
            List<ScenarioDescription> list = [];
            foreach (ScenarioDraft draft in _scenarios)
            {
                ImmutableArray<QuestionTemplate> questions = _questions.TryGetValue(draft.Id, out List<QuestionTemplate>? q) ? [.. q] : [];
                list.Add(new ScenarioDescription(draft.Id, draft.Id[(PackId.Length + 1)..], draft.Title, draft.Summary, draft.Family, draft.Difficulty, [.. draft.Misconfigurations], questions));
            }

            list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return list;
        }

        private void CompileScenario(KindReader r, string id, ContentNode root, ContentNode spec)
        {
            if (!r.Object(spec, "spec", ["summary", "family", "difficulty"], ["implementation", "blueprint", "misconfigurations"]))
            {
                return;
            }

            ContentNode metadata = root.Get("metadata")!;
            _scenarios.Add(new ScenarioDraft(
                id,
                r.File,
                r.Str(metadata, "title", required: false) ?? id,
                r.Str(spec, "summary") ?? string.Empty,
                r.Str(spec, "family") ?? string.Empty,
                r.Int(spec, "difficulty") ?? 1,
                r.StringList(spec, "misconfigurations", required: false)));
        }

        private void CompileQuestions(KindReader r, ContentNode spec)
        {
            if (!r.Object(spec, "spec", ["scenario", "questions"], []))
            {
                return;
            }

            string scenario = r.Str(spec, "scenario") ?? string.Empty;
            List<QuestionTemplate> list = [];
            foreach (ContentNode q in r.List(spec, "questions"))
            {
                if (r.Object(q, "question", ["id", "text", "answer", "evidence"], []))
                {
                    list.Add(new QuestionTemplate(r.Str(q, "id") ?? string.Empty, r.Str(q, "text") ?? string.Empty, r.Str(q, "answer") ?? string.Empty, r.StringList(q, "evidence")));
                }
            }

            _questions[scenario] = list;
        }

        private sealed record ScenarioDraft(string Id, string File, string Title, string Summary, string Family, int Difficulty, ImmutableArray<string> Misconfigurations);
    }
}
