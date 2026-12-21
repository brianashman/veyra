using System.Collections.Generic;
using System.Collections.Immutable;

namespace Veyra.Core.Definitions;

/// <summary>A value of an activity parameter after compilation: scalars, distributions, references and nested structures.</summary>
internal abstract record ParamValue;

internal sealed record TextValue(string Text) : ParamValue;

internal sealed record NumberValue(double Number) : ParamValue;

internal sealed record BoolValue(bool Value) : ParamValue;

internal sealed record DistValue(Distribution Distribution) : ParamValue;

/// <summary>A reference: <c>binding:x</c>, <c>param:x</c> or <c>step:x</c>.</summary>
internal sealed record RefValue(string Kind, string Name) : ParamValue;

internal sealed record ListValue(ImmutableArray<ParamValue> Items) : ParamValue;

internal sealed record MapValue(ImmutableArray<KeyValuePair<string, ParamValue>> Entries) : ParamValue
{
    public ParamValue? Get(string key)
    {
        foreach (KeyValuePair<string, ParamValue> entry in Entries)
        {
            if (entry.Key == key)
            {
                return entry.Value;
            }
        }

        return null;
    }
}

/// <summary>A scenario parameter with its default and range.</summary>
internal sealed record ParameterDef(string Name, string Type, double Default, double? Min, double? Max, string Description);

/// <summary>One attribute test of a selector. <see cref="Operator"/> is eq, in, not, exists, contains, gte or lte.</summary>
internal sealed record AttributeTest(string Path, string Operator, ImmutableArray<ParamValue> Values);

internal abstract record BindingDef(string Name);

/// <summary>Picks world entities by attribute tests (scenario DSL §3.3).</summary>
internal sealed record SelectBinding(string Name, string Entity, ImmutableArray<AttributeTest> Where, int PickCount, SelectBinding? Fallback, string? ThenModification) : BindingDef(Name);

/// <summary>A synthetic external party: Internet addresses from the blueprint's adversary range and a client profile.</summary>
internal sealed record ExternalBinding(string Name, string Kind, int Addresses, string ClientProfile) : BindingDef(Name);

/// <summary>A device on the mobile network with a host name from a grammar.</summary>
internal sealed record DeviceBinding(string Name, string NameGrammar) : BindingDef(Name);

/// <summary>A list of account names to try: directory names, generic names from a dataset, forced inclusions and nonexistent names.</summary>
internal sealed record UserListBinding(string Name, double DirectoryFraction, ParamValue Size, double GenericFraction, string GenericCatalog, ImmutableArray<string> Include, ParamValue UnknownUsers) : BindingDef(Name);

/// <summary>A change of the world before the run (scenario DSL §4.1 <c>worldModifications</c>).</summary>
internal sealed record WorldModification(string Id, string Kind, string Misconfiguration, string? AppliesIfFallbackOf, MapValue Change);

internal enum TimeExpressionKind
{
    DayLocal,
    After,
    Anchor,
}

/// <summary>A local time window: a pair of times of day, or a calendar keyword.</summary>
internal sealed record LocalWindow(double? StartSeconds, double? EndSeconds, string? Calendar);

/// <summary>When a step starts (scenario DSL §3.2).</summary>
internal sealed record TimeExpression(TimeExpressionKind Kind, int Day, LocalWindow? Local, string? AfterStep, Distribution? Delay, bool AnchorEnd, double OffsetSeconds);

/// <summary>A timeline step.</summary>
internal sealed record StepDef(
    string Id,
    string Activity,
    string Actor,
    TimeExpression At,
    string? Within,
    string? RequiresStep,
    string? RequiresOutcome,
    MapValue With,
    ImmutableArray<string> Attack,
    ImmutableArray<KeyValuePair<string, string>> OutcomeGoto);

/// <summary>A benign behavior enabled for a scenario.</summary>
internal sealed record NoiseDef(string Behavior, double Probability);

internal sealed record FieldTest(string Name, string Operator, ImmutableArray<string> Values);

/// <summary>A record matcher: source fields plus an optional process-start form.</summary>
internal sealed record MatchDef(int? EventId, ImmutableArray<FieldTest> Fields, ImmutableArray<string> ProcessStartNames);

internal sealed record CountConstraint(string Operator, double Value)
{
    public bool Holds(double actual) => Operator switch
    {
        "gte" => actual >= Value,
        "lte" => actual <= Value,
        "eq" => actual == Value,
        "gt" => actual > Value,
        "lt" => actual < Value,
        _ => false,
    };
}

/// <summary>A telemetry expectation: what a run must contain.</summary>
internal sealed record ExpectationDef(string Id, string Step, string Source, string? HostBinding, string? HostRole, MatchDef Match, CountConstraint Count, bool Required);

internal sealed record AggregateDef(ImmutableArray<string> GroupBy, double WindowSeconds, string? DistinctCountField, CountConstraint Threshold);

internal sealed record SequenceStep(MatchDef Match, string? As, ImmutableArray<string> GroupBy, CountConstraint? Count, string? SameKey, double? WithinSeconds);

/// <summary>A detection opportunity.</summary>
internal sealed record DetectionDef(string Id, string Title, ImmutableArray<string> Techniques, ImmutableArray<string> Sources, MatchDef? Match, AggregateDef? Aggregate, ImmutableArray<SequenceStep> Sequence, CountConstraint ExpectHits);

/// <summary>One entry of a scenario's test matrix.</summary>
internal sealed record TestDef(string Blueprint, ImmutableArray<ulong> Seeds, int WindowDays, ImmutableArray<string> Postures);

internal sealed record HintDef(int Level, string Text);

/// <summary>A learner question. <see cref="Ref"/> names an entry of the answer key.</summary>
internal sealed record QuestionDef(string Id, string Prompt, string AnswerType, string Ref, double? Tolerance, ImmutableArray<string> Accept, ImmutableArray<KeyValuePair<string, string>> Options, string? ChoicesFrom, ImmutableArray<HintDef> Hints);

/// <summary>An answer template of the answer key.</summary>
internal sealed record AnswerDef(string Ref, string Kind, string Value, string? Expectation, string? Select, string? Evidence, string? Explanation);

internal sealed record QuestionSetDef(string Id, string Scenario, int PointsDefault, int HintCostDefault, ImmutableArray<QuestionDef> Questions);

internal sealed record AnswerKeyDef(string Id, string Scenario, ImmutableArray<AnswerDef> Answers, ImmutableArray<string> TimelineInclude, string InstructorNotes);

/// <summary>A compiled scenario (scenario DSL §4).</summary>
internal sealed record ScenarioDefinition(
    string Id,
    string Version,
    string Title,
    string Summary,
    ImmutableArray<string> Tags,
    string Family,
    int DifficultyBase,
    ImmutableArray<string> DifficultyFactors,
    ImmutableArray<string> Objectives,
    string Briefing,
    string Background,
    string AttackVersion,
    ImmutableArray<string> Blueprints,
    ImmutableArray<string> SupportedPostures,
    string RecommendedPosture,
    string BenignTwin,
    ImmutableArray<ParameterDef> Parameters,
    ImmutableArray<BindingDef> Bindings,
    ImmutableArray<WorldModification> Modifications,
    ImmutableArray<StepDef> Steps,
    ImmutableArray<NoiseDef> Noise,
    ImmutableArray<ExpectationDef> Expectations,
    ImmutableArray<DetectionDef> Detections,
    ImmutableArray<TestDef> Tests,
    QuestionSetDef? Questions,
    AnswerKeyDef? AnswerKey);
