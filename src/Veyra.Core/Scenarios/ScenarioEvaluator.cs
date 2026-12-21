using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Core.Text;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>
/// Sits in front of the run output and checks the scenario's expectations and detections while records stream past
/// (scenario DSL §4.4). Records are never kept except the few candidates of detections.
/// </summary>
internal sealed class ScenarioEvaluator : ISimulationOutput
{
    private readonly ISimulationOutput _inner;
    private readonly Dictionary<uint, SinkInfo> _sinks = [];
    private readonly List<ExpectationState> _expectations = [];
    private readonly List<DetectionState> _detections = [];
    private readonly Dictionary<string, long> _lockoutsByLabel = new(StringComparer.Ordinal);
    private ScenarioPlan? _plan;
    private string _shortId = string.Empty;

    public ScenarioEvaluator(ISimulationOutput inner) => _inner = inner;

    public void Configure(ScenarioPlan plan, WorldModel world)
    {
        _plan = plan;
        _shortId = plan.ShortId;
        Dictionary<string, object?> context = plan.TemplateContext(new RunPlanFacts(new Dictionary<string, object?>()));
        foreach (ExpectationDef expectation in plan.Definition.Expectations)
        {
            HashSet<string> hosts = HostsOf(expectation, plan, world);
            ImmutableArray<FieldMatcher> fields = [.. expectation.Match.Fields.Select(f => new FieldMatcher(f.Name, [.. f.Values.Select(v => Render(v, context))]))];
            _expectations.Add(new ExpectationState(expectation, hosts, fields));
        }

        foreach (DetectionDef detection in plan.Definition.Detections)
        {
            _detections.Add(new DetectionState(detection, Matchers(detection.Match, context), [.. detection.Sequence.Select(s => Matchers(s.Match, context))]));
        }
    }

    /// <summary>Rejects a posture that cannot observe an expectation the scenario marks as required.</summary>
    public void RequireObservable(SensorPosture posture, ContentModelParts parts, WorldModel world)
    {
        foreach (ExpectationState state in _expectations.Where(e => e.Definition.Required))
        {
            IEnumerable<WorldHost> candidates = world.Hosts.Where(h => state.Hosts.Count == 0 || state.Hosts.Contains(h.Name));
            bool observable = candidates.Any(h => posture.ProfilesFor(h.Role, parts.SensorProfiles).Any(p => p.Source == state.Definition.Source));
            if (!observable)
            {
                throw new ScenarioPlanningException("VY3104", $"The sensor posture {posture.Id} cannot observe the required expectation {state.Definition.Id} ({state.Definition.Source}).");
            }
        }
    }

    public void DeclareSink(SinkInfo sink)
    {
        _sinks[sink.Id.Value] = sink;
        _inner.DeclareSink(sink);
    }

    public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
    {
        _inner.Write(sink, record, provenance);
        if (_plan is null)
        {
            return;
        }

        TelemetryRecord body = record.Record;
        if (body is WindowsEventRecord { EventId: 4740 } && provenance.Label != CausalLabel.Benign)
        {
            _lockoutsByLabel[provenance.Label.ToString()] = _lockoutsByLabel.GetValueOrDefault(provenance.Label.ToString()) + 1;
        }
        else if (body is WindowsEventRecord { EventId: 4740 })
        {
            _lockoutsByLabel["Benign"] = _lockoutsByLabel.GetValueOrDefault("Benign") + 1;
        }

        foreach (ExpectationState state in _expectations)
        {
            if (state.Definition.Source != body.Source || provenance.ScenarioId != _shortId || provenance.StepId != state.Definition.Step)
            {
                continue;
            }

            if (state.Hosts.Count > 0 && !state.Hosts.Contains(sink.Host))
            {
                continue;
            }

            if (Matches(state.Definition.Match, state.Fields, body, sink))
            {
                state.Count++;
                state.First ??= record.Id.ToString();
                state.Last = record.Id.ToString();
            }
        }

        foreach (DetectionState state in _detections)
        {
            if (state.Definition.Sources.Length > 0 && !state.Definition.Sources.Contains(body.Source))
            {
                continue;
            }

            if (state.Definition.Match is { } match && Matches(match, state.Matchers, body, sink))
            {
                state.Hits.Add(MakeCandidate(state.Definition, body, sink));
            }

            for (int i = 0; i < state.Definition.Sequence.Length; i++)
            {
                if (Matches(state.Definition.Sequence[i].Match, state.SequenceMatchers[i], body, sink))
                {
                    state.SequenceHits[i].Add(MakeCandidate(state.Definition, body, sink, state.Definition.Sequence[i].GroupBy, state.Definition.Sequence[i].SameKey));
                }
            }
        }
    }

    public void Complete() => _inner.Complete();

    public ScenarioReport BuildReport(ScenarioDefinition definition, ScenarioPlan plan, WorldModel world, string postureId, SensorPosture posture, ContentModelParts parts, SimInstant windowStart, SimInstant windowEnd)
    {
        ImmutableArray<ExpectationResult>.Builder expectations = ImmutableArray.CreateBuilder<ExpectationResult>();
        foreach (ExpectationState state in _expectations)
        {
            ExpectationDef d = state.Definition;
            bool observable = _sinks.Values.Any(s => s.Source == d.Source && (state.Hosts.Count == 0 || state.Hosts.Contains(s.Host)));
            ExpectationStatus status = !observable ? ExpectationStatus.NotObservable : d.Count.Holds(state.Count) ? ExpectationStatus.Met : ExpectationStatus.NotMet;
            expectations.Add(new ExpectationResult(d.Id, d.Step, d.Source, status, state.Count, d.Count.Operator + " " + d.Count.Value.ToString("R", CultureInfo.InvariantCulture), d.Required, state.First ?? string.Empty, state.Last ?? string.Empty));
        }

        ImmutableArray<DetectionResult>.Builder detections = ImmutableArray.CreateBuilder<DetectionResult>();
        foreach (DetectionState state in _detections)
        {
            bool observable = DetectionObservable(state.Definition, posture, parts, world);
            long hits = observable ? CountHits(state) : 0;
            CountConstraint expect = state.Definition.ExpectHits;
            detections.Add(new DetectionResult(state.Definition.Id, state.Definition.Title, hits, expect.Operator + " " + expect.Value.ToString("R", CultureInfo.InvariantCulture), !observable || expect.Holds(hits), observable));
        }

        var outcome = new Dictionary<string, object?>(StringComparer.Ordinal);
        long intrusion = _lockoutsByLabel.GetValueOrDefault("Malicious");
        long userError = _lockoutsByLabel.GetValueOrDefault("BenignSuspicious") + _lockoutsByLabel.GetValueOrDefault("Benign");
        outcome["lockouts"] = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["count"] = (intrusion + userError).ToString(CultureInfo.InvariantCulture),
            ["cause"] = intrusion > 0 && userError > 0 ? "b" : intrusion > 0 ? "i" : "u",
            ["explanation"] = intrusion > 0 && userError > 0 ? "Both the intrusion and user error locked accounts." : intrusion > 0 ? "The intrusion locked accounts." : userError > 0 ? "A device with a stale password locked an account." : "No account was locked out.",
        };

        Dictionary<string, object?> context = plan.TemplateContext(new RunPlanFacts(outcome));
        ImmutableArray<ResolvedAnswer> answers = ResolveAnswers(definition, plan, context, expectations.ToImmutable());
        ImmutableArray<QuestionReport> questions = Questions(definition);
        ImmutableArray<StepReport>.Builder steps = ImmutableArray.CreateBuilder<StepReport>();
        foreach (StepResult step in plan.Ordered)
        {
            steps.Add(new StepReport(
                step.Definition.Id,
                step.Definition.Activity,
                step.Label.ToString(),
                step.Start.ToString(),
                step.End.ToString(),
                step.Outcome,
                step.Definition.Attack,
                [.. step.Outputs.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => new ScenarioFact(o.Key, o.Value))]));
        }

        List<ScenarioFact> facts = [];
        foreach (KeyValuePair<string, ResolvedBinding> binding in plan.Bindings.OrderBy(b => b.Key, StringComparer.Ordinal))
        {
            if (binding.Key.StartsWith('_'))
            {
                continue;
            }

            foreach (KeyValuePair<string, object?> attribute in binding.Value.ToTemplate().OrderBy(a => a.Key, StringComparer.Ordinal))
            {
                facts.Add(new ScenarioFact("bindings." + binding.Key + "." + attribute.Key, Convert.ToString(attribute.Value, CultureInfo.InvariantCulture) ?? string.Empty));
            }
        }

        foreach (StepResult step in plan.Ordered)
        {
            foreach (KeyValuePair<string, string> output in step.Outputs.OrderBy(o => o.Key, StringComparer.Ordinal))
            {
                facts.Add(new ScenarioFact("steps." + step.Definition.Id + ".outputs." + output.Key, output.Value));
            }
        }

        int unobservable = expectations.Count(e => e.Status == ExpectationStatus.NotObservable);
        double difficulty = definition.DifficultyBase + (definition.Noise.Length > 0 ? 0.25 : 0) + (expectations.Count == 0 ? 0 : 0.5 * unobservable / expectations.Count) + ((windowEnd - windowStart).TotalDays >= 14 ? 0.25 : 0);
        return new ScenarioReport(
            plan.ShortId,
            definition.Title,
            definition.Summary,
            Render(definition.Briefing, context),
            Render(definition.Background, context),
            definition.Objectives,
            definition.Family,
            postureId,
            Math.Round(difficulty * 4, MidpointRounding.AwayFromZero) / 4,
            steps.ToImmutable(),
            [.. facts],
            expectations.ToImmutable(),
            detections.ToImmutable(),
            questions,
            answers,
            Render(definition.AnswerKey?.InstructorNotes ?? string.Empty, context),
            [.. definition.Modifications.Select(m => m.Misconfiguration).Where(m => m.Length > 0).Distinct()]);
    }

    /// <summary>A detection is observable when some deployed sensor can produce what it matches (process starts need Sysmon event 1 or process-creation auditing).</summary>
    private static bool DetectionObservable(DetectionDef detection, SensorPosture posture, ContentModelParts parts, WorldModel world)
    {
        if (detection.Sources.Length == 0)
        {
            return true;
        }

        bool processStart = detection.Match?.ProcessStartNames.Length > 0;
        IEnumerable<SensorProfile> profiles = world.Hosts.SelectMany(h => posture.ProfilesFor(h.Role, parts.SensorProfiles)).Distinct();
        foreach (SensorProfile profile in profiles)
        {
            if (!detection.Sources.Contains(profile.Source))
            {
                continue;
            }

            if (!processStart || (profile.Source == SourceIds.WindowsSysmon && profile.SysmonEvents.Contains(1)) || (profile.Source == SourceIds.WindowsSecurity && profile.Audit is { ProcessCreation: true }))
            {
                return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------- matching

    private static ImmutableArray<FieldMatcher> Matchers(MatchDef? match, IReadOnlyDictionary<string, object?> context)
        => match is null ? [] : [.. match.Fields.Select(f => new FieldMatcher(f.Name, [.. f.Values.Select(v => Render(v, context))]))];

    private static string Render(string template, IReadOnlyDictionary<string, object?> context)
        => template.Contains("{{", StringComparison.Ordinal) ? Mustache.Render(template, context) : template;

    private static HashSet<string> HostsOf(ExpectationDef expectation, ScenarioPlan plan, WorldModel world)
    {
        HashSet<string> hosts = new(StringComparer.Ordinal);
        if (expectation.HostBinding is { } binding)
        {
            hosts.Add(plan.Binding(binding).Host!.Name);
        }
        else if (expectation.HostRole is { } role && Enum.TryParse(role, out HostRole parsed))
        {
            foreach (WorldHost host in world.Hosts.Where(h => h.Role == parsed))
            {
                hosts.Add(host.Name);
            }
        }

        return hosts;
    }

    private static bool Matches(MatchDef match, ImmutableArray<FieldMatcher> fields, TelemetryRecord record, SinkInfo sink)
    {
        if (match.ProcessStartNames.Length > 0)
        {
            return record is WindowsEventRecord w && ProcessStartName(w) is { } name && match.ProcessStartNames.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        if (match.EventId is { } eventId && !(record is WindowsEventRecord windows && windows.EventId == eventId))
        {
            return false;
        }

        foreach (FieldMatcher field in fields)
        {
            string? value = Field(record, sink, field.Name);
            if (value is null || !field.Values.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string? ProcessStartName(WindowsEventRecord record)
    {
        if (record.Channel == "Microsoft-Windows-Sysmon/Operational" && record.EventId == 1)
        {
            return Data(record, "OriginalFileName");
        }

        if (record.Channel == "Security" && record.EventId == 4688 && Data(record, "NewProcessName") is { } path)
        {
            return path[(path.LastIndexOf('\\') + 1)..];
        }

        return null;
    }

    private static string? Data(WindowsEventRecord record, string name)
    {
        foreach (KeyValuePair<string, string> pair in record.Data)
        {
            if (pair.Key == name)
            {
                return pair.Value;
            }
        }

        return null;
    }

    /// <summary>Reads a field by its documented name from any record family.</summary>
    internal static string? Field(TelemetryRecord record, SinkInfo sink, string name)
    {
        if (name == "host")
        {
            return sink.Host;
        }

        switch (record)
        {
            case WindowsEventRecord w:
                return name switch
                {
                    "eventId" => w.EventId.ToString(CultureInfo.InvariantCulture),
                    "channel" => w.Channel,
                    "logonSession" => Data(w, "TargetLogonId") ?? Data(w, "SubjectLogonId") ?? Data(w, "LogonId"),
                    _ => Data(w, name),
                };
            case FirewallLogRecord f:
                return name switch
                {
                    "action" => f.Action,
                    "direction" => f.Direction,
                    "protocol" => f.ProtocolName,
                    "interface" => f.Interface,
                    "sourceAddress" => f.SourceIp,
                    "destinationAddress" => f.DestinationIp,
                    "sourcePort" => f.SourcePort.ToString(CultureInfo.InvariantCulture),
                    "destinationPort" => f.DestinationPort.ToString(CultureInfo.InvariantCulture),
                    "ruleNumber" => f.RuleNumber.ToString(CultureInfo.InvariantCulture),
                    _ => null,
                };
            case ZeekDnsRecord z:
                return name switch
                {
                    "query" => z.Query,
                    "qtypeName" => z.QTypeName,
                    "rcodeName" => z.RCodeName,
                    "sourceAddress" => z.OrigHost,
                    "destinationAddress" => z.RespHost,
                    "uid" => z.Uid,
                    _ => null,
                };
            default:
                return null;
        }
    }

    private static Candidate MakeCandidate(DetectionDef definition, TelemetryRecord record, SinkInfo sink, ImmutableArray<string> groupBy = default, string? sameKey = null)
    {
        ImmutableArray<string> keys = groupBy.IsDefault ? definition.Aggregate?.GroupBy ?? [] : groupBy;
        string group = string.Join('\u001f', keys.Select(k => Field(record, sink, k) ?? string.Empty));
        string? distinct = definition.Aggregate?.DistinctCountField is { } field ? Field(record, sink, field) : null;
        string? same = sameKey is null ? null : Field(record, sink, sameKey);
        return new Candidate(record.Timestamp.UtcTicks, group, distinct, same);
    }

    private static long CountHits(DetectionState state)
    {
        DetectionDef d = state.Definition;
        if (d.Sequence.Length > 0)
        {
            return SequenceHits(state);
        }

        if (d.Aggregate is not { } aggregate)
        {
            return state.Hits.Count;
        }

        long hits = 0;
        foreach (IGrouping<string, Candidate> group in state.Hits.GroupBy(h => h.Group))
        {
            List<Candidate> ordered = [.. group.OrderBy(c => c.Ticks)];
            long window = (long)(aggregate.WindowSeconds * TimeSpan.TicksPerSecond);
            int left = 0;
            bool hit = false;
            for (int right = 0; right < ordered.Count && !hit; right++)
            {
                while (ordered[right].Ticks - ordered[left].Ticks > window)
                {
                    left++;
                }

                double measure = aggregate.DistinctCountField is null
                    ? right - left + 1
                    : ordered.Skip(left).Take(right - left + 1).Select(c => c.Distinct ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                hit = aggregate.Threshold.Holds(measure);
            }

            if (hit)
            {
                hits++;
            }
        }

        return hits;
    }

    private static long SequenceHits(DetectionState state)
    {
        DetectionDef d = state.Definition;
        SequenceStep first = d.Sequence[0];
        long hits = 0;
        foreach (IGrouping<string, Candidate> group in state.SequenceHits[0].GroupBy(h => h.Group))
        {
            List<Candidate> ordered = [.. group.OrderBy(c => c.Ticks)];
            int needed = (int)(first.Count?.Value ?? 1);
            if (ordered.Count < needed)
            {
                continue;
            }

            long thresholdTime = ordered[needed - 1].Ticks;
            bool hit = true;
            for (int step = 1; step < d.Sequence.Length && hit; step++)
            {
                SequenceStep next = d.Sequence[step];
                long within = (long)((next.WithinSeconds ?? double.MaxValue / TimeSpan.TicksPerSecond) * TimeSpan.TicksPerSecond);
                long cutoff = thresholdTime;
                hit = state.SequenceHits[step].Any(c => c.Ticks >= cutoff && c.Ticks - cutoff <= within && (next.SameKey is null || string.Equals(c.Same, group.Key, StringComparison.OrdinalIgnoreCase)));
            }

            if (hit)
            {
                hits++;
            }
        }

        return hits;
    }

    // ---------------------------------------------------------------- questions and answers

    private static ImmutableArray<QuestionReport> Questions(ScenarioDefinition definition)
    {
        if (definition.Questions is null)
        {
            return [];
        }

        return [.. definition.Questions.Questions.Select(q => new QuestionReport(
            q.Id,
            q.Prompt,
            q.AnswerType,
            q.Ref,
            [.. q.Options.Select(o => new ScenarioFact(o.Key, o.Value))],
            [.. q.Hints.OrderBy(h => h.Level).Select(h => new HintReport(h.Level, h.Text))]))];
    }

    private static ImmutableArray<ResolvedAnswer> ResolveAnswers(ScenarioDefinition definition, ScenarioPlan plan, Dictionary<string, object?> context, ImmutableArray<ExpectationResult> expectations)
    {
        if (definition.AnswerKey is null)
        {
            return [];
        }

        Dictionary<string, string> types = definition.Questions?.Questions.ToDictionary(q => q.Ref, q => q.AnswerType, StringComparer.Ordinal) ?? [];
        ImmutableArray<ResolvedAnswer>.Builder list = ImmutableArray.CreateBuilder<ResolvedAnswer>();
        foreach (AnswerDef answer in definition.AnswerKey.Answers)
        {
            string value;
            List<string> records = [];
            string explanation = answer.Explanation is null ? string.Empty : Render(answer.Explanation, context);
            switch (answer.Kind)
            {
                case "account":
                    value = plan.Binding(answer.Value).Account!.SamAccountName;
                    break;
                case "record":
                    {
                        ExpectationResult? e = expectations.FirstOrDefault(x => x.Id == answer.Expectation);
                        string id = e is null ? string.Empty : answer.Select == "last" ? e.LastRecord : e.FirstRecord;
                        value = id;
                        if (id.Length > 0)
                        {
                            records.Add(id);
                        }

                        break;
                    }

                case "choice":
                    value = Render(answer.Value, context);
                    break;
                default:
                    value = Render(answer.Value, context);
                    break;
            }

            if (answer.Evidence is { } evidenceExpectation && expectations.FirstOrDefault(x => x.Id == evidenceExpectation) is { } evidence)
            {
                string id = answer.Select == "last" ? evidence.LastRecord : evidence.FirstRecord;
                if (id.Length > 0 && !records.Contains(id))
                {
                    records.Add(id);
                }
            }

            list.Add(new ResolvedAnswer(answer.Ref, types.GetValueOrDefault(answer.Ref, "text"), value, [.. records], explanation));
        }

        return list.ToImmutable();
    }

    private sealed record FieldMatcher(string Name, ImmutableArray<string> Values);

    private sealed record Candidate(long Ticks, string Group, string? Distinct, string? Same);

    private sealed class ExpectationState
    {
        public ExpectationState(ExpectationDef definition, HashSet<string> hosts, ImmutableArray<FieldMatcher> fields)
        {
            Definition = definition;
            Hosts = hosts;
            Fields = fields;
        }

        public ExpectationDef Definition { get; }

        public HashSet<string> Hosts { get; }

        public ImmutableArray<FieldMatcher> Fields { get; }

        public long Count { get; set; }

        public string? First { get; set; }

        public string? Last { get; set; }
    }

    private sealed class DetectionState
    {
        public DetectionState(DetectionDef definition, ImmutableArray<FieldMatcher> matchers, ImmutableArray<ImmutableArray<FieldMatcher>> sequenceMatchers)
        {
            Definition = definition;
            Matchers = matchers;
            SequenceMatchers = sequenceMatchers;
            SequenceHits = [.. definition.Sequence.Select(_ => new List<Candidate>())];
        }

        public DetectionDef Definition { get; }

        public ImmutableArray<FieldMatcher> Matchers { get; }

        public ImmutableArray<ImmutableArray<FieldMatcher>> SequenceMatchers { get; }

        public List<Candidate> Hits { get; } = [];

        public List<List<Candidate>> SequenceHits { get; }
    }
}
