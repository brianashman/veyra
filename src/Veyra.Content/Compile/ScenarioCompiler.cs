using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Veyra.Content.Model;
using Veyra.Core.Definitions;
using Veyra.Core.Scenarios;
using Veyra.Core.Text;

namespace Veyra.Content.Compile;

/// <summary>What the scenario compiler needs from the rest of the pack to validate references.</summary>
internal sealed record ScenarioLinkContext(
    IReadOnlyDictionary<string, AttackCatalog> Attack,
    ISet<string> Blueprints,
    ISet<string> Postures,
    ISet<string> Misconfigurations,
    ISet<string> Grammars,
    ISet<string> ActivityProfiles,
    ISet<string> DatasetKeys,
    string PackId);

/// <summary>Compiles <c>Scenario</c>, <c>QuestionSet</c> and <c>AnswerKey</c> documents (scenario DSL §4 to §7) with the VY12xx diagnostics.</summary>
internal static class ScenarioCompiler
{
    private static readonly string[] _scenarioKeys = ["family", "difficulty", "objectives", "narrative", "attack", "compatibility", "parameters", "bindings", "worldModifications", "timeline", "noise", "expectations", "detections", "tests", "benignTwin"];
    private static readonly string[] _operators = ["in", "not", "exists", "contains", "gte", "lte", "eq"];
    private static readonly string[] _answerTypes = ["ipAddress", "integer", "account", "host", "text", "timestamp", "recordSelection", "singleChoice", "misconfiguration"];

    public static ScenarioDefinition? Compile(KindReader r, string id, ContentNode root, ContentNode spec, ScenarioLinkContext link, QuestionSetDef? questions, AnswerKeyDef? answerKey)
    {
        if (!r.Object(spec, "spec", ["family", "difficulty", "objectives", "narrative", "attack", "compatibility", "bindings", "timeline", "expectations", "detections", "tests", "benignTwin"], ["parameters", "worldModifications", "noise"]))
        {
            return null;
        }

        ContentNode metadata = root.Get("metadata")!;
        string version = r.Str(metadata, "version") ?? string.Empty;
        string title = r.Str(metadata, "title") ?? id;
        string summary = r.Str(metadata, "summary") ?? string.Empty;
        ImmutableArray<string> tags = r.StringList(metadata, "tags");

        ContentNode difficulty = spec.Get("difficulty")!;
        r.Object(difficulty, "difficulty", ["base", "factors"], []);
        int difficultyBase = r.Int(difficulty, "base") ?? 1;
        if (difficultyBase is < 1 or > 5)
        {
            r.Schema(difficulty, "difficulty.base must be 1 to 5.");
        }

        ContentNode narrative = spec.Get("narrative")!;
        r.Object(narrative, "narrative", ["briefing", "background"], []);
        ContentNode attack = spec.Get("attack")!;
        r.Object(attack, "attack", ["version"], []);
        string attackVersion = r.Str(attack, "version") ?? string.Empty;
        if (!link.Attack.TryGetValue(attackVersion, out AttackCatalog? catalog))
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, attack, $"No ATT&CK catalog for release '{attackVersion}' in the pack.");
        }

        ContentNode compatibility = spec.Get("compatibility")!;
        r.Object(compatibility, "compatibility", ["blueprints", "sensorPostures"], ["requires"]);
        ImmutableArray<string> blueprints = r.StringList(compatibility, "blueprints");
        foreach (string blueprint in blueprints.Where(b => !link.Blueprints.Contains(b)))
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, compatibility, $"Unknown blueprint '{blueprint}'.");
        }

        ContentNode postures = compatibility.Get("sensorPostures")!;
        r.Object(postures, "sensorPostures", ["supported", "recommended"], []);
        ImmutableArray<string> supported = r.StringList(postures, "supported");
        string recommended = r.Str(postures, "recommended") ?? string.Empty;
        foreach (string posture in supported.Add(recommended).Where(p => p.Length > 0 && !link.Postures.Contains(Qualify(p, link.PackId))))
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, postures, $"Unknown sensor posture '{posture}'.");
        }

        if (!supported.Contains(recommended))
        {
            r.Schema(postures, "The recommended posture must be one of the supported postures.");
        }

        ImmutableArray<ParameterDef> parameters = ReadParameters(r, spec);
        HashSet<string> parameterNames = [.. parameters.Select(p => p.Name)];
        ImmutableArray<BindingDef> bindings = ReadBindings(r, spec, parameterNames, link);
        var bindingByName = bindings.ToDictionary(b => b.Name, StringComparer.Ordinal);
        ImmutableArray<WorldModification> modifications = ReadModifications(r, spec, bindingByName);
        ImmutableArray<StepDef> steps = ReadSteps(r, spec, bindingByName, parameterNames, catalog);
        ImmutableArray<NoiseDef> noise = ReadNoise(r, spec);
        HashSet<string> stepIds = [.. steps.Select(s => s.Id)];
        CheckTimeline(r, spec, steps);
        ImmutableArray<ExpectationDef> expectations = ReadExpectations(r, spec, steps, bindingByName, parameterNames);
        ImmutableArray<DetectionDef> detections = ReadDetections(r, spec, catalog);
        ImmutableArray<TestDef> tests = ReadTests(r, spec, link);

        foreach (WorldModification modification in modifications)
        {
            if (modification.Misconfiguration.Length > 0 && !link.Misconfigurations.Contains(modification.Misconfiguration))
            {
                r.Error(ContentDiagnosticCodes.ReferenceNotFound, spec.Get("worldModifications"), $"Unknown misconfiguration '{modification.Misconfiguration}'.");
            }

            if (modification.AppliesIfFallbackOf is { } fallbackOf && !bindingByName.ContainsKey(fallbackOf))
            {
                r.Error(ContentDiagnosticCodes.UnknownReference, spec.Get("worldModifications"), $"appliesIf refers to the unknown binding '{fallbackOf}'.");
            }
        }

        foreach (ContentNode benign in new[] { spec.Get("benignTwin")! })
        {
            string twin = benign.Kind == NodeKind.Text ? benign.StringValue : string.Empty;
            if (twin.Length == 0)
            {
                r.Error(ContentDiagnosticCodes.NoBenignTwin, benign, "VY1260: the scenario declares no benign twin and no family exemption. Use benignTwin: <scenario id> or exempt:<reason>.");
            }
        }

        string briefing = r.Str(narrative, "briefing") ?? string.Empty;
        string background = r.Str(narrative, "background") ?? string.Empty;
        CheckTemplate(r, narrative.Get("briefing"), briefing, bindingByName.Keys, stepIds, parameterNames, learnerVisible: true);
        CheckTemplate(r, narrative.Get("background"), background, bindingByName.Keys, stepIds, parameterNames, learnerVisible: false);

        if (questions is not null && answerKey is not null)
        {
            CheckQuestions(r, questions, answerKey, expectations, bindingByName, stepIds, parameterNames, link);
        }
        else
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, root, "The scenario needs a QuestionSet and an AnswerKey with metadata.scenario set to " + id + ".");
        }

        return new ScenarioDefinition(
            id,
            version,
            title,
            summary,
            tags,
            r.Str(spec, "family") ?? string.Empty,
            difficultyBase,
            r.StringList(difficulty, "factors"),
            r.StringList(spec, "objectives"),
            briefing,
            background,
            attackVersion,
            blueprints,
            [.. supported.Select(p => Qualify(p, link.PackId))],
            Qualify(recommended, link.PackId),
            spec.Get("benignTwin")?.StringValue ?? string.Empty,
            parameters,
            bindings,
            modifications,
            steps,
            noise,
            expectations,
            detections,
            tests,
            questions,
            answerKey);
    }

    public static string Qualify(string id, string packId) => id.Contains('/', StringComparison.Ordinal) ? id : packId + "/" + id;

    // ---------------------------------------------------------------- parameters and bindings

    private static ImmutableArray<ParameterDef> ReadParameters(KindReader r, ContentNode spec)
    {
        ImmutableArray<ParameterDef>.Builder list = ImmutableArray.CreateBuilder<ParameterDef>();
        if (spec.Get("parameters") is not { Kind: NodeKind.Mapping } map)
        {
            return list.ToImmutable();
        }

        foreach (KeyValuePair<string, ContentNode> parameter in map.Members)
        {
            ContentNode node = parameter.Value;
            if (!r.Object(node, "parameter " + parameter.Key, ["default"], ["min", "max", "description"]))
            {
                continue;
            }

            ContentNode def = node.Get("default")!;
            bool isBool = def.Kind == NodeKind.Bool;
            double value = isBool ? (def.BoolValue ? 1 : 0) : def.NumberValue;
            if (!isBool && def.Kind is not (NodeKind.Whole or NodeKind.Number))
            {
                r.Schema(def, "A parameter default is a number or true or false.");
            }

            double? min = r.Double(node, "min", required: false);
            double? max = r.Double(node, "max", required: false);
            if ((min is { } lo && value < lo) || (max is { } hi && value > hi))
            {
                r.Schema(node, $"The default of '{parameter.Key}' is outside its range.");
            }

            list.Add(new ParameterDef(parameter.Key, isBool ? "boolean" : "integer", value, min, max, r.Str(node, "description", required: false) ?? string.Empty));
        }

        return list.ToImmutable();
    }

    private static ImmutableArray<BindingDef> ReadBindings(KindReader r, ContentNode spec, HashSet<string> parameters, ScenarioLinkContext link)
    {
        ImmutableArray<BindingDef>.Builder list = ImmutableArray.CreateBuilder<BindingDef>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (spec.Get("bindings") is not { Kind: NodeKind.Mapping } map)
        {
            r.Schema(spec.Get("bindings"), "bindings must be a mapping.");
            return list.ToImmutable();
        }

        foreach (KeyValuePair<string, ContentNode> binding in map.Members)
        {
            ContentNode node = binding.Value;
            BindingDef? def = null;
            if (node.Get("select") is not null)
            {
                def = ReadSelect(r, binding.Key, node, seen, parameters);
            }
            else if (node.Get("external") is { } external)
            {
                if (r.Object(node, "binding " + binding.Key, ["external"], []) && r.Object(external, "external", ["kind", "infrastructure", "clientProfile"], []))
                {
                    ContentNode infrastructure = external.Get("infrastructure")!;
                    r.Object(infrastructure, "infrastructure", ["addressFrom", "hosting"], ["addresses"]);
                    string clientProfile = r.Str(external, "clientProfile") ?? string.Empty;
                    if (!link.ActivityProfiles.Contains(Qualify(clientProfile, link.PackId)))
                    {
                        r.Error(ContentDiagnosticCodes.ReferenceNotFound, external, $"Unknown activity profile '{clientProfile}'.");
                    }

                    def = new ExternalBinding(binding.Key, r.Str(external, "kind") ?? "adversary", r.Int(infrastructure, "addresses", required: false) ?? 1, clientProfile);
                }
            }
            else if (node.Get("device") is { } device)
            {
                if (r.Object(node, "binding " + binding.Key, ["device"], []) && r.Object(device, "device", ["grammar"], []))
                {
                    string grammar = Qualify(r.Str(device, "grammar") ?? string.Empty, link.PackId);
                    if (!link.Grammars.Contains(grammar))
                    {
                        r.Error(ContentDiagnosticCodes.ReferenceNotFound, device, $"Unknown grammar '{grammar}'.");
                    }

                    def = new DeviceBinding(binding.Key, grammar);
                }
            }
            else if (node.Get("usernames") is { } usernames)
            {
                if (r.Object(node, "binding " + binding.Key, ["usernames"], []) && r.Object(usernames, "usernames", ["fromDirectory", "generic", "size"], ["include", "unknownUsers"]))
                {
                    ContentNode directory = usernames.Get("fromDirectory")!;
                    ContentNode generic = usernames.Get("generic")!;
                    r.Object(directory, "fromDirectory", ["fraction"], []);
                    r.Object(generic, "generic", ["catalog", "fraction"], []);
                    string catalog = r.Str(generic, "catalog") ?? string.Empty;
                    if (!link.DatasetKeys.Contains(catalog))
                    {
                        r.Error(ContentDiagnosticCodes.ReferenceNotFound, generic, $"Unknown blueprint dataset key '{catalog}'.");
                    }

                    ParamValue size = Value(r, usernames.Get("size")!, parameters, "size");
                    ParamValue unknown = usernames.Get("unknownUsers") is { } u ? Value(r, u, parameters, "unknownUsers") : new BoolValue(true);
                    ImmutableArray<string> includes = [.. r.StringList(usernames, "include", required: false).Select(i => i.StartsWith("binding:", StringComparison.Ordinal) ? i["binding:".Length..] : i)];
                    def = new UserListBinding(binding.Key, r.Double(directory, "fraction") ?? 0.7, size, r.Double(generic, "fraction") ?? 0.3, catalog, includes, unknown);
                }
            }
            else
            {
                r.Schema(node, $"Binding '{binding.Key}' needs one of select, external, device or usernames.");
            }

            if (def is not null)
            {
                if (!seen.Add(binding.Key))
                {
                    r.Error(ContentDiagnosticCodes.DuplicateId, node, "Duplicate binding: " + binding.Key);
                }

                list.Add(def);
                seen.Add(binding.Key);
            }
        }

        return list.ToImmutable();
    }

    private static SelectBinding? ReadSelect(KindReader r, string name, ContentNode node, HashSet<string> known, HashSet<string> parameters)
    {
        if (!r.Object(node, "binding " + name, ["select"], ["where", "pick", "fallback"]) && node.Get("select") is null)
        {
            return null;
        }

        string entity = r.Str(node, "select") ?? string.Empty;
        if (entity is not ("host" or "account"))
        {
            r.Schema(node.Get("select"), "select must be host or account.");
            return null;
        }

        ImmutableArray<AttributeTest>.Builder tests = ImmutableArray.CreateBuilder<AttributeTest>();
        if (node.Get("where") is { } where)
        {
            Flatten(r, "", where, tests, parameters);
        }

        ImmutableArray<string> allowed = entity == "host" ? SelectorSchema.HostPaths : SelectorSchema.AccountPaths;
        foreach (AttributeTest test in tests)
        {
            if (!allowed.Contains(test.Path))
            {
                r.Error(ContentDiagnosticCodes.UnknownAttribute, node.Get("where"), $"VY1211: '{test.Path}' is not an attribute of a {entity}. Known: {string.Join(", ", allowed)}.");
            }

            foreach (ParamValue value in test.Values)
            {
                if (value is RefValue { Kind: "binding" } reference && !known.Contains(reference.Name))
                {
                    r.Error(ContentDiagnosticCodes.UnknownReference, node.Get("where"), $"The selector refers to the binding '{reference.Name}', which is not declared before it.");
                }
            }
        }

        int count = 1;
        if (node.Get("pick") is { } pick && r.Object(pick, "pick", [], ["count", "weightBy"]))
        {
            count = r.Int(pick, "count", required: false) ?? 1;
            if (pick.Get("weightBy") is { } weight)
            {
                r.Error(ContentDiagnosticCodes.UnknownAttribute, weight, "weightBy is not supported in Phase 1.");
            }
        }

        SelectBinding? fallback = null;
        string? then = null;
        if (node.Get("fallback") is { } fb)
        {
            ContentNode body = fb;
            then = r.Str(body, "then", required: false);
            fallback = ReadSelectBody(r, name, body, known, parameters);
        }

        return new SelectBinding(name, entity, tests.ToImmutable(), count, fallback, then);
    }

    private static SelectBinding? ReadSelectBody(KindReader r, string name, ContentNode node, HashSet<string> known, HashSet<string> parameters)
    {
        if (!r.Object(node, "fallback", ["select"], ["where", "pick", "then"]))
        {
            return null;
        }

        var shell = ContentNode.Mapping([.. node.Members.Where(m => m.Key != "then")], node.Position);
        return ReadSelect(r, name, shell, known, parameters);
    }

    private static void Flatten(KindReader r, string prefix, ContentNode node, ImmutableArray<AttributeTest>.Builder tests, HashSet<string> parameters)
    {
        if (node.Kind != NodeKind.Mapping)
        {
            tests.Add(new AttributeTest(prefix, "eq", [Value(r, node, parameters, prefix)]));
            return;
        }

        foreach (KeyValuePair<string, ContentNode> member in node.Members)
        {
            if (Array.IndexOf(_operators, member.Key) >= 0 && prefix.Length > 0)
            {
                ContentNode v = member.Value;
                ImmutableArray<ParamValue> values = v.Kind == NodeKind.Array ? [.. v.Items.Select(i => Value(r, i, parameters, prefix))] : [Value(r, v, parameters, prefix)];
                tests.Add(new AttributeTest(prefix, member.Key, values));
            }
            else
            {
                Flatten(r, prefix.Length == 0 ? member.Key : prefix + "." + member.Key, member.Value, tests, parameters);
            }
        }
    }

    private static ImmutableArray<WorldModification> ReadModifications(KindReader r, ContentNode spec, Dictionary<string, BindingDef> bindings)
    {
        ImmutableArray<WorldModification>.Builder list = ImmutableArray.CreateBuilder<WorldModification>();
        foreach (ContentNode m in r.List(spec, "worldModifications", required: false))
        {
            if (!r.Object(m, "world modification", ["id", "change"], ["when", "misconfiguration", "appliesIf"]))
            {
                continue;
            }

            ContentNode change = m.Get("change")!;
            string kind;
            if (change.Get("natPortForward") is not null)
            {
                kind = "natPortForward";
            }
            else if (change.Get("password") is not null)
            {
                kind = "password";
            }
            else
            {
                r.Schema(change, "A change is natPortForward or password.");
                continue;
            }

            ContentNode body = change.Get(kind)!;
            ParamValue value = Value(r, body, [], kind);
            string? appliesIf = null;
            if (m.Get("appliesIf") is { } applies && r.Object(applies, "appliesIf", ["bindingUsedFallback"], []))
            {
                appliesIf = r.Str(applies, "bindingUsedFallback");
            }

            if (value is MapValue map)
            {
                list.Add(new WorldModification(r.Str(m, "id") ?? string.Empty, kind, r.Str(m, "misconfiguration", required: false) ?? string.Empty, appliesIf, map));
            }
        }

        _ = bindings;
        return list.ToImmutable();
    }

    // ---------------------------------------------------------------- timeline

    private static ImmutableArray<StepDef> ReadSteps(KindReader r, ContentNode spec, Dictionary<string, BindingDef> bindings, HashSet<string> parameters, AttackCatalog? attack)
    {
        ImmutableArray<StepDef>.Builder list = ImmutableArray.CreateBuilder<StepDef>();
        HashSet<string> ids = new(StringComparer.Ordinal);
        List<ContentNode> nodes = [.. r.List(spec, "timeline")];
        HashSet<string> allStepIds = [.. nodes.Select(n => n.Get("id")?.StringValue ?? string.Empty)];
        foreach (ContentNode step in nodes)
        {
            if (!r.Object(step, "step", ["id", "activity", "actor", "at"], ["within", "requires", "with", "attack", "outcomes"]))
            {
                continue;
            }

            string id = r.Str(step, "id") ?? string.Empty;
            if (!ids.Add(id))
            {
                r.Error(ContentDiagnosticCodes.DuplicateId, step, "Duplicate step id: " + id);
            }

            string activityId = r.Str(step, "activity") ?? string.Empty;
            Activity? activity = ActivityCatalog.Find(activityId);
            if (activity is null)
            {
                r.Error(ContentDiagnosticCodes.UnknownActivity, step.Get("activity"), $"Unknown activity '{activityId}'. Known: {string.Join(", ", ActivityCatalog.Ids.Order(StringComparer.Ordinal))}.");
            }

            string actor = Ref(r, step.Get("actor")!, "binding", out string actorName) ? actorName : string.Empty;
            if (actor.Length > 0 && !bindings.ContainsKey(actor))
            {
                r.Error(ContentDiagnosticCodes.UnknownReference, step.Get("actor"), $"The actor refers to the unknown binding '{actor}'.");
            }
            else if (activity is not null && actor.Length > 0 && !ActorFits(activity.ActorKind, bindings[actor]))
            {
                r.Error(ContentDiagnosticCodes.ActivityParameterInvalid, step.Get("actor"), $"Activity {activityId} needs a {activity.ActorKind} actor, but binding '{actor}' is a {bindings[actor].GetType().Name}.");
            }

            MapValue with = new([]);
            if (step.Get("with") is { } withNode)
            {
                if (withNode.Kind == NodeKind.Mapping && Value(r, withNode, parameters, "with") is MapValue map)
                {
                    with = map;
                    foreach (KeyValuePair<string, ParamValue> entry in map.Entries)
                    {
                        if (activity is not null && !activity.Parameters.Contains(entry.Key))
                        {
                            r.Error(ContentDiagnosticCodes.ActivityParameterInvalid, withNode, $"Activity {activityId} has no parameter '{entry.Key}'. Parameters: {string.Join(", ", activity.Parameters)}.");
                        }

                        CheckReferences(r, withNode, entry.Value, bindings, parameters);
                    }
                }
            }

            if (activity is not null)
            {
                foreach (string required in activity.Required.Where(k => with.Get(k) is null))
                {
                    r.Error(ContentDiagnosticCodes.ActivityParameterInvalid, step, $"Activity {activityId} needs the parameter '{required}'.");
                }
            }

            string? within = step.Get("within") is { } w && Ref(r, w, "step", out string stepName) ? stepName : null;
            string? requiresStep = null;
            string? requiresOutcome = null;
            if (step.Get("requires") is { } requires && r.Object(requires, "requires", ["outcome"], []) && requires.Get("outcome") is { } outcome && r.Object(outcome, "outcome", ["step", "is"], []))
            {
                requiresStep = r.Str(outcome, "step");
                requiresOutcome = r.Str(outcome, "is");
            }

            ImmutableArray<string> techniques = r.StringList(step, "attack", required: false);
            CheckTechniques(r, step.Get("attack"), techniques, attack);
            ImmutableArray<KeyValuePair<string, string>>.Builder gotos = ImmutableArray.CreateBuilder<KeyValuePair<string, string>>();
            if (step.Get("outcomes") is { Kind: NodeKind.Mapping } outcomes)
            {
                foreach (KeyValuePair<string, ContentNode> o in outcomes.Members)
                {
                    if (o.Value.Get("goto")?.StringValue is { } target)
                    {
                        if (target != "end" && !allStepIds.Contains(target))
                        {
                            r.Error(ContentDiagnosticCodes.TimelineCycle, o.Value, $"goto refers to the unknown step '{target}'.");
                        }

                        gotos.Add(new KeyValuePair<string, string>(o.Key, target));
                    }
                }
            }

            TimeExpression? at = ReadTime(r, step.Get("at")!);
            if (at is not null)
            {
                foreach (string dependency in new[] { at.AfterStep, within, requiresStep }.OfType<string>())
                {
                    if (!allStepIds.Contains(dependency))
                    {
                        r.Error(ContentDiagnosticCodes.UnknownReference, step, $"Step '{id}' refers to the unknown step '{dependency}'.");
                    }
                }

                list.Add(new StepDef(id, activityId, actor, at, within, requiresStep, requiresOutcome, with, techniques, gotos.ToImmutable()));
            }
        }

        return list.ToImmutable();
    }

    private static bool ActorFits(string kind, BindingDef binding) => kind switch
    {
        "external" => binding is ExternalBinding,
        "device" => binding is DeviceBinding,
        "account" => binding is SelectBinding { Entity: "account" },
        "any" => binding is ExternalBinding or SelectBinding { Entity: "account" },
        _ => true,
    };

    private static void CheckReferences(KindReader r, ContentNode at, ParamValue value, Dictionary<string, BindingDef> bindings, HashSet<string> parameters)
    {
        switch (value)
        {
            case RefValue { Kind: "binding" } b when !bindings.ContainsKey(b.Name):
                r.Error(ContentDiagnosticCodes.UnknownReference, at, $"Unknown binding '{b.Name}'.");
                break;
            case RefValue { Kind: "param" } p when !parameters.Contains(p.Name):
                r.Error(ContentDiagnosticCodes.UnknownReference, at, $"Unknown parameter '{p.Name}'.");
                break;
            case ListValue list:
                foreach (ParamValue item in list.Items)
                {
                    CheckReferences(r, at, item, bindings, parameters);
                }

                break;
            case MapValue map:
                foreach (KeyValuePair<string, ParamValue> entry in map.Entries)
                {
                    CheckReferences(r, at, entry.Value, bindings, parameters);
                }

                break;
        }
    }

    private static void CheckTechniques(KindReader r, ContentNode? at, ImmutableArray<string> techniques, AttackCatalog? catalog)
    {
        if (catalog is null)
        {
            return;
        }

        foreach (string id in techniques)
        {
            AttackTechnique? technique = catalog.Find(id);
            if (technique is null)
            {
                r.Error(ContentDiagnosticCodes.UnknownTechnique, at, $"The ATT&CK technique {id} is not in release {catalog.Version}.");
            }
            else if (technique.Revoked || technique.Deprecated)
            {
                r.Error(ContentDiagnosticCodes.RevokedTechnique, at, $"The ATT&CK technique {id} is revoked or deprecated in release {catalog.Version}.");
            }
        }
    }

    private static void CheckTimeline(KindReader r, ContentNode spec, ImmutableArray<StepDef> steps)
    {
        var byId = steps.ToDictionary(s => s.Id, StringComparer.Ordinal);
        HashSet<string> visiting = [];
        HashSet<string> done = [];
        bool Visit(string id)
        {
            if (done.Contains(id))
            {
                return true;
            }

            if (!visiting.Add(id))
            {
                return false;
            }

            if (byId.TryGetValue(id, out StepDef? step))
            {
                foreach (string dependency in new[] { step.At.AfterStep, step.Within, step.RequiresStep }.OfType<string>())
                {
                    if (!Visit(dependency))
                    {
                        return false;
                    }
                }
            }

            visiting.Remove(id);
            done.Add(id);
            return true;
        }

        foreach (StepDef step in steps)
        {
            if (!Visit(step.Id))
            {
                r.Error(ContentDiagnosticCodes.TimelineCycle, spec.Get("timeline"), $"The timeline has a cycle through step '{step.Id}'.");
                return;
            }
        }
    }

    private static TimeExpression? ReadTime(KindReader r, ContentNode node)
    {
        if (node.Kind != NodeKind.Mapping)
        {
            r.Schema(node, "at must be a mapping.");
            return null;
        }

        if (node.Get("when") is not null)
        {
            r.Schema(node, "'when' conditions are not supported in Phase 1.");
            return null;
        }

        if (node.Get("day") is not null)
        {
            if (!r.Object(node, "at", ["day", "local"], []))
            {
                return null;
            }

            LocalWindow? window = ReadWindow(r, node.Get("local")!);
            return window is null ? null : new TimeExpression(TimeExpressionKind.DayLocal, r.Int(node, "day") ?? 0, window, null, null, false, 0);
        }

        if (node.Get("after") is not null)
        {
            if (!r.Object(node, "at", ["after"], ["delay", "local"]))
            {
                return null;
            }

            string after = Ref(r, node.Get("after")!, "step", out string name) ? name : string.Empty;
            Distribution? delay = r.Dist(node, "delay", required: false);
            LocalWindow? window = node.Get("local") is { } local ? ReadWindow(r, local) : null;
            return new TimeExpression(TimeExpressionKind.After, 0, window, after, delay, false, 0);
        }

        if (node.Get("anchor") is not null)
        {
            if (!r.Object(node, "at", ["anchor"], ["offset"]))
            {
                return null;
            }

            string anchor = r.Str(node, "anchor") ?? string.Empty;
            if (anchor is not ("window.start" or "window.end"))
            {
                r.Schema(node.Get("anchor"), "anchor must be window.start or window.end.");
                return null;
            }

            double offset = 0;
            if (node.Get("offset") is { } offsetNode)
            {
                string text = offsetNode.StringValue;
                bool negative = text.StartsWith('-');
                if (!ValueParsers.TryParseDurationSeconds(negative ? text[1..] : text, out offset))
                {
                    r.Schema(offsetNode, "offset must be an ISO 8601 duration, optionally negative.");
                    return null;
                }

                offset = negative ? -offset : offset;
            }

            return new TimeExpression(TimeExpressionKind.Anchor, 0, null, null, null, anchor == "window.end", offset);
        }

        r.Schema(node, "at needs day and local, after, or anchor.");
        return null;
    }

    private static LocalWindow? ReadWindow(KindReader r, ContentNode node)
    {
        if (!r.Object(node, "local window", [], ["between", "calendar"]))
        {
            return null;
        }

        if (node.Get("calendar") is { } calendar)
        {
            string name = calendar.StringValue;
            if (name is not ("businessHours" or "afterHours" or "weekend" or "workdays"))
            {
                r.Schema(calendar, "calendar must be businessHours, afterHours, weekend or workdays.");
                return null;
            }

            return new LocalWindow(null, null, name);
        }

        ImmutableArray<string> between = r.StringList(node, "between");
        if (between.Length != 2 || !ValueParsers.TryParseTimeOfDaySeconds(between[0], out double start) || !ValueParsers.TryParseTimeOfDaySeconds(between[1], out double end))
        {
            r.Schema(node.Get("between"), "between needs two times like \"19:30\".");
            return null;
        }

        return new LocalWindow(start, end, null);
    }

    private static ImmutableArray<NoiseDef> ReadNoise(KindReader r, ContentNode spec)
    {
        ImmutableArray<NoiseDef>.Builder list = ImmutableArray.CreateBuilder<NoiseDef>();
        foreach (ContentNode n in r.List(spec, "noise", required: false))
        {
            if (r.Object(n, "noise", ["behavior", "probability"], []))
            {
                string behavior = r.Str(n, "behavior") ?? string.Empty;
                if (behavior != "benign.stale-mobile-credentials")
                {
                    r.Error(ContentDiagnosticCodes.UnknownActivity, n, $"Phase 1 noise supports benign.stale-mobile-credentials, not '{behavior}'.");
                }

                double probability = r.Double(n, "probability") ?? 0;
                if (probability is < 0 or > 1)
                {
                    r.Schema(n, "probability must be between 0 and 1.");
                }

                list.Add(new NoiseDef(behavior, probability));
            }
        }

        return list.ToImmutable();
    }

    // ---------------------------------------------------------------- expectations, detections, tests

    private static ImmutableArray<ExpectationDef> ReadExpectations(KindReader r, ContentNode spec, ImmutableArray<StepDef> steps, Dictionary<string, BindingDef> bindings, HashSet<string> parameters)
    {
        ImmutableArray<ExpectationDef>.Builder list = ImmutableArray.CreateBuilder<ExpectationDef>();
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (ContentNode e in r.List(spec, "expectations"))
        {
            if (!r.Object(e, "expectation", ["id", "step", "source", "match", "count"], ["host", "required"]))
            {
                continue;
            }

            string id = r.Str(e, "id") ?? string.Empty;
            if (!ids.Add(id))
            {
                r.Error(ContentDiagnosticCodes.DuplicateId, e, "Duplicate expectation id: " + id);
            }

            string stepId = r.Str(e, "step") ?? string.Empty;
            StepDef? step = steps.FirstOrDefault(s => s.Id == stepId);
            if (step is null)
            {
                r.Error(ContentDiagnosticCodes.UnknownReference, e.Get("step"), $"Unknown step '{stepId}'.");
            }

            string source = r.Str(e, "source") ?? string.Empty;
            Activity? activity = step is null ? null : ActivityCatalog.Find(step.Activity);
            if (activity is not null && !activity.Produces.Contains(source))
            {
                r.Error(ContentDiagnosticCodes.ExpectationSourceImpossible, e.Get("source"), $"No action of activity {activity.Id} can produce {source}. It produces: {string.Join(", ", activity.Produces)}.");
            }

            string? hostBinding = null;
            string? hostRole = null;
            if (e.Get("host") is { } host)
            {
                if (host.Kind == NodeKind.Text && Ref(r, host, "binding", out string binding))
                {
                    hostBinding = binding;
                    if (!bindings.ContainsKey(binding))
                    {
                        r.Error(ContentDiagnosticCodes.UnknownReference, host, $"Unknown binding '{binding}'.");
                    }
                }
                else if (host.Kind == NodeKind.Mapping && r.Object(host, "host", ["role"], []))
                {
                    hostRole = r.Str(host, "role");
                }
            }

            MatchDef? match = ReadMatch(r, e.Get("match")!);
            CountConstraint? count = ReadCount(r, e.Get("count")!);
            if (match is not null)
            {
                HashSet<string> stepNames = [.. steps.Select(s => s.Id)];
                foreach (FieldTest field in match.Fields)
                {
                    foreach (string value in field.Values)
                    {
                        CheckTemplate(r, e.Get("match"), value, bindings.Keys, stepNames, parameters, learnerVisible: false);
                    }
                }
            }
            if (match is not null && count is not null)
            {
                list.Add(new ExpectationDef(id, stepId, source, hostBinding, hostRole, match, count, r.Bool(e, "required", required: false) ?? false));
            }
        }

        return list.ToImmutable();
    }

    private static MatchDef? ReadMatch(KindReader r, ContentNode node)
    {
        if (!r.Object(node, "match", [], ["eventId", "fields", "processStart"]))
        {
            return null;
        }

        ImmutableArray<FieldTest>.Builder fields = ImmutableArray.CreateBuilder<FieldTest>();
        if (node.Get("fields") is { Kind: NodeKind.Mapping } map)
        {
            foreach (KeyValuePair<string, ContentNode> field in map.Members)
            {
                if (field.Value.Kind == NodeKind.Mapping)
                {
                    if (r.Object(field.Value, "field " + field.Key, ["in"], []))
                    {
                        fields.Add(new FieldTest(field.Key, "in", r.StringList(field.Value, "in")));
                    }
                }
                else
                {
                    fields.Add(new FieldTest(field.Key, "eq", [r.Str(map, field.Key) ?? string.Empty]));
                }
            }
        }

        ImmutableArray<string> names = [];
        if (node.Get("processStart") is { } processStart && r.Object(processStart, "processStart", ["originalFileName"], []) && processStart.Get("originalFileName") is { } name && r.Object(name, "originalFileName", ["in"], []))
        {
            names = r.StringList(name, "in");
        }

        return new MatchDef(r.Int(node, "eventId", required: false), fields.ToImmutable(), names);
    }

    private static CountConstraint? ReadCount(KindReader r, ContentNode node)
    {
        if (node.Kind != NodeKind.Mapping || node.Members.Length != 1)
        {
            r.Schema(node, "A count constraint has one operator: gte, lte, eq, gt or lt.");
            return null;
        }

        KeyValuePair<string, ContentNode> member = node.Members[0];
        if (member.Key is not ("gte" or "lte" or "eq" or "gt" or "lt") || member.Value.Kind is not (NodeKind.Whole or NodeKind.Number))
        {
            r.Schema(node, "A count constraint is gte, lte, eq, gt or lt with a number.");
            return null;
        }

        return new CountConstraint(member.Key, member.Value.NumberValue);
    }

    private static ImmutableArray<DetectionDef> ReadDetections(KindReader r, ContentNode spec, AttackCatalog? attack)
    {
        ImmutableArray<DetectionDef>.Builder list = ImmutableArray.CreateBuilder<DetectionDef>();
        foreach (ContentNode d in r.List(spec, "detections"))
        {
            if (!r.Object(d, "detection", ["id", "title", "techniques", "sources", "expect"], ["match", "aggregate", "sequence"]))
            {
                continue;
            }

            ImmutableArray<string> techniques = r.StringList(d, "techniques");
            CheckTechniques(r, d.Get("techniques"), techniques, attack);
            MatchDef? match = d.Get("match") is { } m ? ReadMatch(r, m) : null;
            AggregateDef? aggregate = null;
            if (d.Get("aggregate") is { } a && r.Object(a, "aggregate", ["groupBy", "window"], ["distinctCount", "threshold", "count"]))
            {
                double window = 0;
                string windowText = r.Str(a, "window") ?? string.Empty;
                if (!ValueParsers.TryParseDurationSeconds(windowText, out window))
                {
                    r.Schema(a.Get("window"), "window must be an ISO 8601 duration.");
                }

                ContentNode? thresholdNode = a.Get("threshold") ?? a.Get("count");
                CountConstraint? threshold = thresholdNode is null ? null : ReadCount(r, thresholdNode);
                if (threshold is not null)
                {
                    aggregate = new AggregateDef(r.StringList(a, "groupBy"), window, r.Str(a, "distinctCount", required: false), threshold);
                }
            }

            ImmutableArray<SequenceStep>.Builder sequence = ImmutableArray.CreateBuilder<SequenceStep>();
            foreach (ContentNode s in r.List(d, "sequence", required: false))
            {
                if (!r.Object(s, "sequence step", ["match"], ["as", "groupBy", "count", "sameKey", "within"]))
                {
                    continue;
                }

                MatchDef? stepMatch = ReadMatch(r, s.Get("match")!);
                double? within = null;
                if (s.Get("within") is { } w && ValueParsers.TryParseDurationSeconds(w.StringValue, out double seconds))
                {
                    within = seconds;
                }

                if (stepMatch is not null)
                {
                    sequence.Add(new SequenceStep(stepMatch, r.Str(s, "as", required: false), r.StringList(s, "groupBy", required: false), s.Get("count") is { } c ? ReadCount(r, c) : null, r.Str(s, "sameKey", required: false), within));
                }
            }

            ContentNode expect = d.Get("expect")!;
            CountConstraint? hits = r.Object(expect, "expect", ["hits"], []) ? ReadCount(r, expect.Get("hits")!) : null;
            if (hits is not null)
            {
                list.Add(new DetectionDef(r.Str(d, "id") ?? string.Empty, r.Str(d, "title") ?? string.Empty, techniques, r.StringList(d, "sources"), match, aggregate, sequence.ToImmutable(), hits));
            }
        }

        return list.ToImmutable();
    }

    private static ImmutableArray<TestDef> ReadTests(KindReader r, ContentNode spec, ScenarioLinkContext link)
    {
        ImmutableArray<TestDef>.Builder list = ImmutableArray.CreateBuilder<TestDef>();
        foreach (ContentNode t in r.List(spec, "tests"))
        {
            if (!r.Object(t, "test", ["blueprint", "seeds", "window", "postures"], []))
            {
                continue;
            }

            string blueprint = r.Str(t, "blueprint") ?? string.Empty;
            if (!link.Blueprints.Contains(blueprint))
            {
                r.Error(ContentDiagnosticCodes.ReferenceNotFound, t.Get("blueprint"), $"Unknown blueprint '{blueprint}'.");
            }

            ImmutableArray<ulong>.Builder seeds = ImmutableArray.CreateBuilder<ulong>();
            foreach (ContentNode seed in r.List(t, "seeds"))
            {
                if (seed.Kind == NodeKind.Whole && seed.IntegerValue >= 0)
                {
                    seeds.Add((ulong)seed.IntegerValue);
                }
                else
                {
                    r.Schema(seed, "Seeds are non-negative integers.");
                }
            }

            int days = 7;
            if (r.Str(t, "window") is { } window)
            {
                days = ValueParsers.TryParseDurationSeconds(window, out double seconds) ? (int)Math.Round(seconds / 86400) : 0;
                if (days is < 1 or > 30)
                {
                    r.Schema(t.Get("window"), "window must be a duration of 1 to 30 days, for example P7D.");
                    days = 7;
                }
            }

            ImmutableArray<string> postures = [.. r.StringList(t, "postures").Select(p => Qualify(p, link.PackId))];
            foreach (string posture in postures.Where(p => !link.Postures.Contains(p)))
            {
                r.Error(ContentDiagnosticCodes.ReferenceNotFound, t.Get("postures"), $"Unknown sensor posture '{posture}'.");
            }

            list.Add(new TestDef(blueprint, seeds.ToImmutable(), days, postures));
        }

        return list.ToImmutable();
    }

    // ---------------------------------------------------------------- templates

    private static void CheckTemplate(KindReader r, ContentNode? at, string text, IEnumerable<string> bindings, HashSet<string> steps, HashSet<string> parameters, bool learnerVisible)
    {
        if (!text.Contains("{{", StringComparison.Ordinal))
        {
            return;
        }

        IReadOnlyList<string> paths = Mustache.Paths(text, out string? error);
        if (error is not null)
        {
            r.Error(ContentDiagnosticCodes.TemplateInvalid, at, error);
            return;
        }

        HashSet<string> bindingSet = [.. bindings];
        foreach (string path in paths)
        {
            string[] parts = path.Split('.');
            bool ok = parts[0] switch
            {
                "bindings" => parts.Length >= 3 && bindingSet.Contains(parts[1]),
                "steps" => parts.Length >= 3 && steps.Contains(parts[1]),
                "params" => parts.Length == 2 && parameters.Contains(parts[1]),
                "world" => parts.Length == 2,
                "outcome" => parts.Length >= 2,
                _ => false,
            };
            if (!ok)
            {
                r.Error(ContentDiagnosticCodes.TemplateUnknownPath, at, $"VY1270: the template refers to the unknown path '{path}'.");
            }

            if (learnerVisible && parts[0] is "bindings" or "steps" or "outcome")
            {
                r.Error(ContentDiagnosticCodes.TemplateUnknownPath, at, $"VY1270: learner-visible text must not use ground-truth path '{path}'.");
            }
        }
    }

    // ---------------------------------------------------------------- question sets and answer keys

    public static QuestionSetDef? Questions(KindReader r, string id, ContentNode root, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["questions"], ["scoring"]))
        {
            return null;
        }

        string scenario = root.Get("metadata")?.Get("scenario")?.StringValue ?? string.Empty;
        int points = 10;
        int hintCost = 2;
        if (spec.Get("scoring") is { } scoring && r.Object(scoring, "scoring", [], ["pointsDefault", "hintCostDefault"]))
        {
            points = r.Int(scoring, "pointsDefault", required: false) ?? 10;
            hintCost = r.Int(scoring, "hintCostDefault", required: false) ?? 2;
        }

        ImmutableArray<QuestionDef>.Builder list = ImmutableArray.CreateBuilder<QuestionDef>();
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (ContentNode q in r.List(spec, "questions"))
        {
            if (!r.Object(q, "question", ["id", "prompt", "answer"], ["hints"]))
            {
                continue;
            }

            string qid = r.Str(q, "id") ?? string.Empty;
            if (!ids.Add(qid))
            {
                r.Error(ContentDiagnosticCodes.DuplicateId, q, "Duplicate question id: " + qid);
            }

            ContentNode answer = q.Get("answer")!;
            if (!r.Object(answer, "answer", ["type", "ref"], ["tolerance", "accept", "options", "choicesFrom"]))
            {
                continue;
            }

            string type = r.Str(answer, "type") ?? string.Empty;
            if (Array.IndexOf(_answerTypes, type) < 0)
            {
                r.Schema(answer.Get("type"), $"Unknown answer type '{type}'. Known: {string.Join(", ", _answerTypes)}.");
            }

            ImmutableArray<KeyValuePair<string, string>>.Builder options = ImmutableArray.CreateBuilder<KeyValuePair<string, string>>();
            foreach (ContentNode option in r.List(answer, "options", required: false))
            {
                if (r.Object(option, "option", ["id", "text"], []))
                {
                    options.Add(new KeyValuePair<string, string>(r.Str(option, "id") ?? string.Empty, r.Str(option, "text") ?? string.Empty));
                }
            }

            if (type == "singleChoice" && options.Count < 2)
            {
                r.Schema(answer, "A single-choice question needs at least two options.");
            }

            ImmutableArray<HintDef>.Builder hints = ImmutableArray.CreateBuilder<HintDef>();
            foreach (ContentNode hint in r.List(q, "hints", required: false))
            {
                if (r.Object(hint, "hint", ["level", "text"], []))
                {
                    hints.Add(new HintDef(r.Int(hint, "level") ?? 1, r.Str(hint, "text") ?? string.Empty));
                }
            }

            list.Add(new QuestionDef(qid, r.Str(q, "prompt") ?? string.Empty, type, r.Str(answer, "ref") ?? string.Empty, r.Double(answer, "tolerance", required: false), r.StringList(answer, "accept", required: false), options.ToImmutable(), r.Str(answer, "choicesFrom", required: false), hints.ToImmutable()));
        }

        return new QuestionSetDef(id, scenario, points, hintCost, list.ToImmutable());
    }

    public static AnswerKeyDef? AnswerKey(KindReader r, string id, ContentNode root, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["answers"], ["timeline", "instructorNotes"]))
        {
            return null;
        }

        string scenario = root.Get("metadata")?.Get("scenario")?.StringValue ?? string.Empty;
        ImmutableArray<AnswerDef>.Builder answers = ImmutableArray.CreateBuilder<AnswerDef>();
        if (spec.Get("answers") is { Kind: NodeKind.Mapping } map)
        {
            foreach (KeyValuePair<string, ContentNode> entry in map.Members)
            {
                ContentNode node = entry.Value;
                if (node.Kind != NodeKind.Mapping)
                {
                    r.Schema(node, "An answer is a mapping.");
                    continue;
                }

                string? Evidence() => node.Get("evidence") is { } ev && r.Object(ev, "evidence", ["expectation"], ["select"]) ? r.Str(ev, "expectation") : null;
                if (node.Get("value") is not null && r.Object(node, "answer", ["value"], []))
                {
                    answers.Add(new AnswerDef(entry.Key, "value", r.Str(node, "value") ?? string.Empty, null, null, null, null));
                }
                else if (node.Get("account") is not null && r.Object(node, "answer", ["account"], []))
                {
                    Ref(r, node.Get("account")!, "binding", out string binding);
                    answers.Add(new AnswerDef(entry.Key, "account", binding, null, null, null, null));
                }
                else if (node.Get("record") is { } record && r.Object(node, "answer", ["record"], []) && r.Object(record, "record", ["expectation"], ["select"]))
                {
                    answers.Add(new AnswerDef(entry.Key, "record", string.Empty, r.Str(record, "expectation"), r.Str(record, "select", required: false) ?? "first", null, null));
                }
                else if (node.Get("choice") is not null && r.Object(node, "answer", ["choice"], ["evidence", "explanation"]))
                {
                    answers.Add(new AnswerDef(entry.Key, "choice", r.Str(node, "choice") ?? string.Empty, null, node.Get("evidence")?.Get("select")?.StringValue ?? "first", Evidence(), r.Str(node, "explanation", required: false)));
                }
                else if (node.Get("misconfiguration") is not null && r.Object(node, "answer", ["misconfiguration"], []))
                {
                    answers.Add(new AnswerDef(entry.Key, "misconfiguration", r.Str(node, "misconfiguration") ?? string.Empty, null, null, null, null));
                }
                else
                {
                    r.Schema(node, $"Answer '{entry.Key}' must be value, account, record, choice or misconfiguration.");
                }
            }
        }
        else
        {
            r.Schema(spec.Get("answers"), "answers must be a mapping of ref to answer.");
        }

        ImmutableArray<string> include = [];
        if (spec.Get("timeline") is { } timeline && r.Object(timeline, "timeline", ["include"], ["granularity"]))
        {
            include = r.StringList(timeline, "include");
        }

        return new AnswerKeyDef(id, scenario, answers.ToImmutable(), include, r.Str(spec, "instructorNotes", required: false) ?? string.Empty);
    }

    private static void CheckQuestions(KindReader r, QuestionSetDef questions, AnswerKeyDef key, ImmutableArray<ExpectationDef> expectations, Dictionary<string, BindingDef> bindings, HashSet<string> steps, HashSet<string> parameters, ScenarioLinkContext link)
    {
        HashSet<string> refs = [.. questions.Questions.Select(q => q.Ref)];
        HashSet<string> answered = [.. key.Answers.Select(a => a.Ref)];
        foreach (QuestionDef q in questions.Questions.Where(q => !answered.Contains(q.Ref)))
        {
            r.Error(ContentDiagnosticCodes.QuestionAnswerMismatch, null, $"VY1250: question {q.Id} refers to the missing answer '{q.Ref}'.");
        }

        foreach (AnswerDef a in key.Answers.Where(a => !refs.Contains(a.Ref)))
        {
            r.Error(ContentDiagnosticCodes.QuestionAnswerMismatch, null, $"VY1250: the answer '{a.Ref}' is never asked.");
        }

        HashSet<string> expectationIds = [.. expectations.Select(e => e.Id)];
        foreach (AnswerDef answer in key.Answers)
        {
            if (answer.Expectation is { } expectation && !expectationIds.Contains(expectation))
            {
                r.Error(ContentDiagnosticCodes.UnknownReference, null, $"The answer '{answer.Ref}' refers to the unknown expectation '{expectation}'.");
            }

            if (answer.Evidence is { } evidence && !expectationIds.Contains(evidence))
            {
                r.Error(ContentDiagnosticCodes.UnknownReference, null, $"The answer '{answer.Ref}' refers to the unknown expectation '{evidence}'.");
            }

            if (answer.Kind == "account" && !bindings.ContainsKey(answer.Value))
            {
                r.Error(ContentDiagnosticCodes.UnknownReference, null, $"The answer '{answer.Ref}' refers to the unknown binding '{answer.Value}'.");
            }

            if (answer.Kind == "misconfiguration" && !link.Misconfigurations.Contains(answer.Value))
            {
                r.Error(ContentDiagnosticCodes.ReferenceNotFound, null, $"The answer '{answer.Ref}' refers to the unknown misconfiguration '{answer.Value}'.");
            }

            CheckTemplate(r, null, answer.Value, bindings.Keys, steps, parameters, learnerVisible: false);
            if (answer.Explanation is { } explanation)
            {
                CheckTemplate(r, null, explanation, bindings.Keys, steps, parameters, learnerVisible: false);
            }
        }
    }

    // ---------------------------------------------------------------- values

    private static bool Ref(KindReader r, ContentNode node, string kind, out string name)
    {
        name = string.Empty;
        string prefix = kind + ":";
        if (node.Kind == NodeKind.Text && node.StringValue.StartsWith(prefix, StringComparison.Ordinal))
        {
            name = node.StringValue[prefix.Length..];
            return true;
        }

        r.Schema(node, $"Expected a reference like {prefix}name.");
        return false;
    }

    private static ParamValue Value(KindReader r, ContentNode node, HashSet<string> parameters, string what)
    {
        switch (node.Kind)
        {
            case NodeKind.Text:
                {
                    string text = node.StringValue;
                    foreach (string kind in new[] { "binding", "param", "step" })
                    {
                        if (text.StartsWith(kind + ":", StringComparison.Ordinal))
                        {
                            string name = text[(kind.Length + 1)..];
                            if (kind == "param" && parameters.Count > 0 && !parameters.Contains(name))
                            {
                                r.Error(ContentDiagnosticCodes.UnknownReference, node, $"Unknown parameter '{name}'.");
                            }

                            return new RefValue(kind, name);
                        }
                    }

                    return text.Length > 1 && text[0] == 'P' && ValueParsers.TryParseDurationSeconds(text, out double seconds) ? new NumberValue(seconds) : new TextValue(text);
                }

            case NodeKind.Whole:
            case NodeKind.Number:
                return new NumberValue(node.NumberValue);
            case NodeKind.Bool:
                return new BoolValue(node.BoolValue);
            case NodeKind.Array:
                return new ListValue([.. node.Items.Select(i => Value(r, i, parameters, what))]);
            case NodeKind.Mapping:
                if (node.Get("dist") is not null)
                {
                    Distribution? dist = r.DistOf(node, what);
                    return dist is null ? new TextValue(string.Empty) : new DistValue(dist);
                }

                return new MapValue([.. node.Members.Select(m => new KeyValuePair<string, ParamValue>(m.Key, Value(r, m.Value, parameters, what + "." + m.Key)))]);
            default:
                return new TextValue(string.Empty);
        }
    }
}
