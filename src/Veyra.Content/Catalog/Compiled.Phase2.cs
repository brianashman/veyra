using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Veyra.Content.Compile;
using Veyra.Content.Model;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Content.Catalog;

public static partial class ContentLoader
{
    internal sealed partial class Compiled
    {
        private readonly List<RawScenario> _rawScenarios = [];
        private readonly Dictionary<string, (string File, QuestionSetDef Definition)> _questions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string File, AnswerKeyDef Definition)> _answerKeys = new(StringComparer.Ordinal);

        public Dictionary<string, ScenarioDefinition> Scenarios { get; } = new(StringComparer.Ordinal);

        public bool TryDispatchPhase2(Session session, KindReader r, string kind, string id, ContentNode spec, ContentNode root)
        {
            _ = session;
            switch (kind)
            {
                case "Scenario":
                    _rawScenarios.Add(new RawScenario(r.File, id, root, spec));
                    return true;
                case "QuestionSet":
                    if (ScenarioCompiler.Questions(r, id, root, spec) is { } questions)
                    {
                        _questions[questions.Scenario] = (r.File, questions);
                    }

                    return true;
                case "AnswerKey":
                    if (ScenarioCompiler.AnswerKey(r, id, root, spec) is { } key)
                    {
                        _answerKeys[key.Scenario] = (r.File, key);
                    }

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
            var link = new ScenarioLinkContext(
                AttackCatalogs,
                new HashSet<string>(Blueprints.Keys, StringComparer.Ordinal),
                new HashSet<string>(SensorPostures.Keys, StringComparer.Ordinal),
                new HashSet<string>(Misconfigurations.Select(m => m.Id), StringComparer.Ordinal),
                new HashSet<string>(Grammars.Keys, StringComparer.Ordinal),
                new HashSet<string>(ActivityProfiles.Keys, StringComparer.Ordinal),
                new HashSet<string>(Blueprints.Values.SelectMany(b => b.Datasets.Keys), StringComparer.Ordinal),
                PackId);
            foreach (RawScenario raw in _rawScenarios)
            {
                var r = new KindReader(raw.File, diagnostics);
                _questions.TryGetValue(raw.Id, out (string File, QuestionSetDef Definition) questions);
                _answerKeys.TryGetValue(raw.Id, out (string File, AnswerKeyDef Definition) key);
                ScenarioDefinition? definition = ScenarioCompiler.Compile(r, raw.Id, raw.Root, raw.Spec, link, questions.Definition, key.Definition);
                if (definition is not null)
                {
                    Add(Scenarios, raw.Id, definition, r, raw.Root);
                }
            }

            foreach (string scenario in _questions.Keys.Concat(_answerKeys.Keys).Distinct().Where(s => !_rawScenarios.Any(raw => raw.Id == s)))
            {
                diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.ReferenceNotFound, $"A question set or answer key refers to the unknown scenario '{scenario}'.", new DiagnosticLocation(File: _questions.TryGetValue(scenario, out (string File, QuestionSetDef Definition) q) ? q.File : _answerKeys[scenario].File)));
            }

            foreach (ScenarioDefinition scenario in Scenarios.Values)
            {
                string twin = scenario.BenignTwin;
                if (twin.StartsWith("exempt:", StringComparison.Ordinal))
                {
                    continue;
                }

                string qualified = ScenarioCompiler.Qualify(twin, PackId);
                if (qualified == scenario.Id || !Scenarios.ContainsKey(qualified))
                {
                    diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.NoBenignTwin, $"VY1260: the benign twin '{twin}' of {scenario.Id} is not another scenario of the pack.", new DiagnosticLocation(File: _rawScenarios.First(s => s.Id == scenario.Id).File)));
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
                TemplateSets = TemplateSets.ToImmutableDictionary(StringComparer.Ordinal),
                SensorProfiles = SensorProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                SensorPostures = SensorPostures.ToImmutableDictionary(StringComparer.Ordinal),
                PlatformProfiles = PlatformProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                BehaviorProfiles = BehaviorProfiles.ToImmutableDictionary(StringComparer.Ordinal),
                Blueprints = Blueprints.ToImmutableDictionary(StringComparer.Ordinal),
                Scenarios = Scenarios.ToImmutableDictionary(StringComparer.Ordinal),
                Datasets = new DatasetTables(weighted.ToImmutable(), Lists.ToImmutableDictionary(StringComparer.Ordinal)),
            };
        }

        public IEnumerable<ScenarioDescription> ScenarioDescriptions()
        {
            List<ScenarioDescription> list = [];
            foreach (ScenarioDefinition s in Scenarios.Values)
            {
                list.Add(new ScenarioDescription(
                    s.Id,
                    s.Id[(PackId.Length + 1)..],
                    s.Title,
                    s.Summary,
                    s.Family,
                    s.DifficultyBase,
                    s.Tags,
                    s.Blueprints,
                    s.SupportedPostures,
                    s.RecommendedPosture,
                    [.. s.Parameters.Select(p => new ScenarioParameterInfo(p.Name, p.Type, p.Default, p.Min, p.Max, p.Description))],
                    s.Questions?.Questions.Length ?? 0,
                    s.Tests.Sum(t => t.Seeds.Length * Math.Max(1, t.Postures.Length)),
                    s.Objectives,
                    s.Briefing,
                    s.Background));
            }

            list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return list;
        }

        private sealed record RawScenario(string File, string Id, ContentNode Root, ContentNode Spec);
    }
}
