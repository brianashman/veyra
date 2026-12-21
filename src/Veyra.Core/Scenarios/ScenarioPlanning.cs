using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>A binding after selection.</summary>
internal sealed record ResolvedBinding(string Name, string Kind, WorldHost? Host, WorldAccount? Account, string? Address, string? SecondaryAddress, string? DeviceName, ImmutableArray<string> Names)
{
    public IReadOnlyDictionary<string, object?> ToTemplate()
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal) { ["kind"] = Kind };
        if (Host is { } h)
        {
            map["name"] = h.Name;
            map["fqdn"] = h.Fqdn;
            map["address"] = h.IpAddress;
            map["role"] = h.Role.ToString();
            map["os"] = h.OsProduct;
        }

        if (Account is { } a)
        {
            map["name"] = a.SamAccountName;
            map["sam"] = a.SamAccountName;
            map["displayName"] = a.DisplayName;
            map["sid"] = a.Sid;
            map["department"] = a.Department;
            map["title"] = a.Title;
        }

        if (Address is not null)
        {
            map["address"] = Address;
        }

        if (SecondaryAddress is not null)
        {
            map["secondaryAddress"] = SecondaryAddress;
        }

        if (DeviceName is not null)
        {
            map["name"] = DeviceName;
        }

        if (!Names.IsDefault && Names.Length > 0)
        {
            map["count"] = Names.Length;
        }

        return map;
    }
}

/// <summary>The planned result of one step.</summary>
internal sealed record StepResult(StepDef Definition, CausalLabel Label, SimInstant Start, SimInstant End, string Outcome, ImmutableDictionary<string, string> Outputs, bool Skipped);

/// <summary>A scenario planned against a world: bindings, applied modifications and scheduled steps.</summary>
internal sealed class ScenarioPlan
{
    private readonly Dictionary<string, ResolvedBinding> _bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StepResult> _steps = new(StringComparer.Ordinal);
    private readonly List<StepResult> _ordered = [];

    public ScenarioPlan(ScenarioDefinition definition, string shortId, IReadOnlyDictionary<string, double> parameters, WorldModel world)
    {
        Definition = definition;
        ShortId = shortId;
        Parameters = parameters;
        World = world;
    }

    public ScenarioDefinition Definition { get; }

    public string ShortId { get; }

    public IReadOnlyDictionary<string, double> Parameters { get; }

    public WorldModel World { get; }

    public IReadOnlyDictionary<string, ResolvedBinding> Bindings => _bindings;

    public IReadOnlyDictionary<string, StepResult> Steps => _steps;

    public IReadOnlyList<StepResult> Ordered => _ordered;

    public HashSet<string> FallbackUsed { get; } = new(StringComparer.Ordinal);

    public void Add(ResolvedBinding binding) => _bindings[binding.Name] = binding;

    public void Add(StepResult step)
    {
        _steps[step.Definition.Id] = step;
        _ordered.Add(step);
    }

    public ResolvedBinding Binding(string name) => _bindings.TryGetValue(name, out ResolvedBinding? binding) ? binding : throw new InvalidOperationException("Unknown binding: " + name);

    /// <summary>Builds the template context used by narrative text, expectations and the answer key.</summary>
    public Dictionary<string, object?> TemplateContext(RunPlanFacts facts)
    {
        var bindings = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, ResolvedBinding> pair in _bindings)
        {
            bindings[pair.Key] = pair.Value.ToTemplate();
        }

        var steps = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (StepResult step in _ordered)
        {
            var outputs = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> output in step.Outputs)
            {
                outputs[output.Key] = output.Value;
            }

            steps[step.Definition.Id] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["start"] = step.Start.ToString(),
                ["end"] = step.End.ToString(),
                ["outcome"] = step.Outcome,
                ["outputs"] = outputs,
            };
        }

        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, double> pair in Parameters)
        {
            parameters[pair.Key] = pair.Value.ToString("R", CultureInfo.InvariantCulture);
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["bindings"] = bindings,
            ["steps"] = steps,
            ["params"] = parameters,
            ["world"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["organization"] = World.OrganizationName, ["domain"] = World.DnsDomain, ["netbios"] = World.NetBiosDomain, ["publicAddress"] = World.PublicFirewallAddress },
            ["outcome"] = facts.Outcome,
        };
    }
}

/// <summary>Facts that only exist after a run (lockout causes and similar), supplied to templates.</summary>
internal sealed record RunPlanFacts(IReadOnlyDictionary<string, object?> Outcome);

/// <summary>Everything an activity needs to plan itself.</summary>
internal sealed class ActivityContext
{
    public ActivityContext(ScenarioPlan plan, StepDef step, SimInstant start, DeterministicRandom random, SimulationEngine engine, ContentModelParts parts, SimInstant windowStart, SimInstant windowEnd, RandomStreamKey stream)
    {
        Plan = plan;
        Step = step;
        Start = start;
        Random = random;
        Engine = engine;
        Parts = parts;
        WindowStart = windowStart;
        WindowEnd = windowEnd;
        Stream = stream;
        Args = new Arguments(plan, step.With);
    }

    public ScenarioPlan Plan { get; }

    public StepDef Step { get; }

    public SimInstant Start { get; }

    public DeterministicRandom Random { get; }

    public SimulationEngine Engine { get; }

    public ContentModelParts Parts { get; }

    public SimInstant WindowStart { get; }

    public SimInstant WindowEnd { get; }

    public RandomStreamKey Stream { get; }

    public Arguments Args { get; }

    public WorldModel World => Plan.World;

    public CausalLabel Label { get; init; }

    public CausalContext NewCause()
    {
        ActivityId activity = Engine.NewActivity();
        return new CausalContext(activity, Label, Plan.ShortId, Step.Id, null, Stream / "activity" / (long)activity.Value);
    }

    public void Schedule(SimInstant at, ActionRequest request, CausalContext cause)
    {
        if (at >= WindowEnd + TimeSpan.FromDays(2))
        {
            return;
        }

        Engine.ScheduleAction(at, request, cause);
    }
}

/// <summary>Typed access to a step's <c>with</c> arguments, resolving <c>binding:</c> and <c>param:</c> references.</summary>
internal sealed class Arguments
{
    private readonly ScenarioPlan _plan;
    private readonly MapValue _with;

    public Arguments(ScenarioPlan plan, MapValue with)
    {
        _plan = plan;
        _with = with;
    }

    public bool Has(string key) => _with.Get(key) is not null;

    public ParamValue? Raw(string key) => _with.Get(key);

    public ResolvedBinding Binding(string key)
        => Raw(key) is RefValue { Kind: "binding" } r ? _plan.Binding(r.Name) : throw new InvalidOperationException($"Argument '{key}' must be a binding reference.");

    public WorldHost Host(string key) => Binding(key).Host ?? throw new InvalidOperationException($"Argument '{key}' must refer to a host.");

    public WorldAccount Account(string key) => Binding(key).Account ?? throw new InvalidOperationException($"Argument '{key}' must refer to an account.");

    public double Number(string key, double fallback)
    {
        switch (Raw(key))
        {
            case NumberValue n:
                return n.Number;
            case RefValue { Kind: "param" } r:
                return _plan.Parameters[r.Name];
            case DistValue d:
                return d.Distribution.A;
            default:
                return fallback;
        }
    }

    public int Int(string key, int fallback) => (int)Math.Round(Number(key, fallback), MidpointRounding.AwayFromZero);

    public bool Bool(string key, bool fallback) => Raw(key) switch
    {
        BoolValue b => b.Value,
        RefValue { Kind: "param" } r => _plan.Parameters[r.Name] != 0,
        _ => fallback,
    };

    public Distribution Dist(string key, Distribution fallback) => Raw(key) switch
    {
        DistValue d => d.Distribution,
        NumberValue n => Distribution.Fixed(n.Number),
        RefValue { Kind: "param" } r => Distribution.Fixed(_plan.Parameters[r.Name]),
        _ => fallback,
    };

    public string Text(string key, string fallback) => Raw(key) is TextValue t ? t.Text : fallback;

    public ImmutableArray<ParamValue> List(string key) => Raw(key) is ListValue l ? l.Items : [];

    public MapValue? Map(string key) => Raw(key) as MapValue;
}
