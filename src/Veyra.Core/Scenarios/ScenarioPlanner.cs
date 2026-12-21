using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>The attributes selectors may test (scenario DSL §3.3). The content validator uses these lists for VY1211.</summary>
internal static class SelectorSchema
{
    public static readonly ImmutableArray<string> HostPaths = ["role", "roles", "name", "address", "owner", "os.product"];

    public static readonly ImmutableArray<string> AccountPaths = ["kind", "enabled", "owner", "owner.department", "department", "administrator", "hasStaleMobileDevice", "password.strength", "entitlements"];

    public static readonly ImmutableArray<string> Operators = ["eq", "in", "not", "exists", "contains", "gte", "lte"];
}

/// <summary>A scenario cannot be planned for this world, window or posture (VY3xxx run-planning codes).</summary>
public sealed class ScenarioPlanningException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="code">The diagnostic code, for example <c>VY3105</c>.</param>
    /// <param name="message">The message.</param>
    public ScenarioPlanningException(string code, string message)
        : base(code + ": " + message)
    {
        Code = code;
    }

    /// <summary>Gets the diagnostic code.</summary>
    public string Code { get; }
}

/// <summary>Resolves bindings, applies world modifications and plans every step of a scenario (scenario DSL §10 <c>IScenarioCompiler</c>).</summary>
internal static class ScenarioPlanner
{
    public static ScenarioPlan Plan(
        ScenarioDefinition definition,
        string shortId,
        IReadOnlyDictionary<string, string> overrides,
        WorldModel world,
        ContentModelParts parts,
        SimulationEngine engine,
        RandomStreamKey root,
        SimInstant windowStart,
        SimInstant windowEnd)
    {
        RandomStreamKey stream = root / "scenario" / shortId;
        Dictionary<string, double> parameters = ResolveParameters(definition, overrides);
        var plan = new ScenarioPlan(definition, shortId, parameters, world);

        if (definition.Blueprints.Length > 0 && !definition.Blueprints.Contains(world.Blueprint!.Id))
        {
            throw new ScenarioPlanningException("VY3101", $"The scenario is not compatible with blueprint {world.Blueprint.Id}. Compatible blueprints: {string.Join(", ", definition.Blueprints)}.");
        }

        foreach (BindingDef binding in definition.Bindings)
        {
            plan.Add(ResolveBinding(binding, plan, world, parts, stream / "bindings" / binding.Name, parameters));
        }

        foreach (WorldModification modification in definition.Modifications)
        {
            if (modification.AppliesIfFallbackOf is { } name && !plan.FallbackUsed.Contains(name))
            {
                continue;
            }

            Apply(modification, plan, world);
        }

        HashSet<string> stopped = [];
        bool stopRest = false;
        foreach (StepDef step in Order(definition.Steps))
        {
            if (stopRest || (step.RequiresStep is { } req && (!plan.Steps.TryGetValue(req, out StepResult? required) || required.Skipped || required.Outcome != step.RequiresOutcome)))
            {
                plan.Add(new StepResult(step, CausalLabel.Benign, windowStart, windowStart, "skipped", ImmutableDictionary<string, string>.Empty, Skipped: true));
                continue;
            }

            Activity activity = ActivityCatalog.Find(step.Activity) ?? throw new ScenarioPlanningException("VY1201", "Unknown activity " + step.Activity);
            RandomStreamKey stepStream = stream / "steps" / step.Id;
            var random = DeterministicRandom.Open(stepStream);
            SimInstant start = ResolveStart(step, plan, world, windowStart, windowEnd, random);
            if (start >= windowEnd)
            {
                throw new ScenarioPlanningException("VY3105", $"The scenario does not fit the window: step '{step.Id}' starts at {start}, after the window ends at {windowEnd}. Use a longer window.");
            }

            if (step.Within is { } within && plan.Steps.TryGetValue(within, out StepResult? outer) && (start < outer.Start || start > outer.End))
            {
                throw new ScenarioPlanningException("VY3106", $"Step '{step.Id}' must run inside the session of step '{within}'.");
            }

            var context = new ActivityContext(plan, step, start, random, engine, parts, windowStart, windowEnd, stepStream) { Label = activity.Label };
            StepResult result = activity.Plan(context);
            if (step.Within is { } insideOf && plan.Steps.TryGetValue(insideOf, out StepResult? host) && result.End > host.End)
            {
                throw new ScenarioPlanningException("VY3106", $"Step '{step.Id}' ends at {result.End}, after the session of step '{insideOf}' ends at {host.End}.");
            }

            plan.Add(result);
            foreach (KeyValuePair<string, string> goto_ in step.OutcomeGoto)
            {
                if (goto_.Key == result.Outcome && goto_.Value == "end")
                {
                    stopRest = true;
                }
            }
        }

        _ = stopped;
        PlanNoise(plan, world, parts, engine, stream, windowStart, windowEnd);
        return plan;
    }

    private static Dictionary<string, double> ResolveParameters(ScenarioDefinition definition, IReadOnlyDictionary<string, string> overrides)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ParameterDef parameter in definition.Parameters)
        {
            double value = parameter.Default;
            if (overrides.TryGetValue(parameter.Name, out string? text))
            {
                if (parameter.Type == "boolean")
                {
                    value = text.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1 : text.Equals("false", StringComparison.OrdinalIgnoreCase) ? 0 : throw new ScenarioPlanningException("VY3102", $"Parameter {parameter.Name} must be true or false.");
                }
                else if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    throw new ScenarioPlanningException("VY3102", $"Parameter {parameter.Name} must be a number.");
                }
            }

            if ((parameter.Min is { } min && value < min) || (parameter.Max is { } max && value > max))
            {
                throw new ScenarioPlanningException("VY3102", $"Parameter {parameter.Name} = {value.ToString(CultureInfo.InvariantCulture)} is outside {parameter.Min?.ToString(CultureInfo.InvariantCulture)}..{parameter.Max?.ToString(CultureInfo.InvariantCulture)}.");
            }

            values[parameter.Name] = value;
        }

        foreach (string name in overrides.Keys)
        {
            if (!values.ContainsKey(name))
            {
                throw new ScenarioPlanningException("VY3102", $"The scenario has no parameter '{name}'. Parameters: {string.Join(", ", definition.Parameters.Select(p => p.Name))}.");
            }
        }

        return values;
    }

    private static IEnumerable<StepDef> Order(ImmutableArray<StepDef> steps)
    {
        List<StepDef> pending = [.. steps];
        HashSet<string> done = [];
        while (pending.Count > 0)
        {
            StepDef next = pending.FirstOrDefault(s => Dependencies(s).All(done.Contains)) ?? throw new ScenarioPlanningException("VY1230", "The timeline has a cycle.");

            pending.Remove(next);
            done.Add(next.Id);
            yield return next;
        }
    }

    private static IEnumerable<string> Dependencies(StepDef step)
    {
        if (step.At.AfterStep is { } after)
        {
            yield return after;
        }

        if (step.Within is { } within)
        {
            yield return within;
        }

        if (step.RequiresStep is { } requires)
        {
            yield return requires;
        }
    }

    // ---------------------------------------------------------------- bindings

    private static ResolvedBinding ResolveBinding(BindingDef binding, ScenarioPlan plan, WorldModel world, ContentModelParts parts, RandomStreamKey stream, IReadOnlyDictionary<string, double> parameters)
    {
        var random = DeterministicRandom.Open(stream);
        switch (binding)
        {
            case SelectBinding select:
                return ResolveSelect(select, plan, world, random, usedFallback: false);
            case ExternalBinding external:
                return new ResolvedBinding(external.Name, "external", null, null, world.AdversaryAddresses[0], external.Addresses > 1 ? world.AdversaryAddresses[1] : null, null, []);
            case DeviceBinding device:
                {
                    string name = parts.Grammars[device.NameGrammar].Expand(random.Fork("device-name"));
                    string address = world.MobileSubnetPrefix + random.NextInt32(20, 200).ToString(CultureInfo.InvariantCulture);
                    return new ResolvedBinding(device.Name, "device", null, null, address, null, name, []);
                }

            case UserListBinding list:
                return ResolveUserList(list, plan, world, parts, random, parameters);
            default:
                throw new InvalidOperationException("Unknown binding type.");
        }
    }

    private static ResolvedBinding ResolveSelect(SelectBinding select, ScenarioPlan plan, WorldModel world, DeterministicRandom random, bool usedFallback)
    {
        List<object> candidates = [];
        if (select.Entity == "host")
        {
            candidates.AddRange(world.Hosts.Where(h => select.Where.All(t => Matches(h, t, plan, world))));
        }
        else
        {
            candidates.AddRange(world.Accounts.Where(a => select.Where.All(t => Matches(a, t, plan, world))));
        }

        if (candidates.Count == 0)
        {
            if (select.Fallback is { } fallback)
            {
                plan.FallbackUsed.Add(select.Name);
                return ResolveSelect(fallback with { Name = select.Name }, plan, world, random, usedFallback: true);
            }

            throw new ScenarioPlanningException("VY3103", $"Binding '{select.Name}' matched no {select.Entity} and has no fallback.");
        }

        object picked = candidates[random.NextInt32(0, candidates.Count)];
        _ = usedFallback;
        return picked is WorldHost host
            ? new ResolvedBinding(select.Name, "host", host, null, host.IpAddress, null, null, [])
            : new ResolvedBinding(select.Name, "account", null, (WorldAccount)picked, null, null, null, []);
    }

    private static ResolvedBinding ResolveUserList(UserListBinding list, ScenarioPlan plan, WorldModel world, ContentModelParts parts, DeterministicRandom random, IReadOnlyDictionary<string, double> parameters)
    {
        double size = Resolve(list.Size, parameters);
        bool includeUnknown = Resolve(list.UnknownUsers, parameters) != 0;
        List<string> directory = [.. world.Accounts.Where(a => !a.IsAdministrator && a.SamAccountName != world.RemoteWorkerAccount).Select(a => a.SamAccountName)];
        Shuffle(directory, random);
        int directoryCount = Math.Min(directory.Count, (int)Math.Round(size * list.DirectoryFraction, MidpointRounding.AwayFromZero));
        List<string> names = directory.GetRange(0, directoryCount);
        if (includeUnknown)
        {
            ImmutableArray<string> generic = parts.Datasets.Lists[world.Blueprint!.Datasets[list.GenericCatalog]];
            List<string> pool = [.. generic];
            Shuffle(pool, random);
            names.AddRange(pool.GetRange(0, Math.Min(pool.Count, (int)Math.Round(size * list.GenericFraction, MidpointRounding.AwayFromZero))));
        }

        foreach (string include in list.Include)
        {
            string sam = plan.Binding(include).Account?.SamAccountName ?? throw new InvalidOperationException("Included binding must be an account.");
            if (!names.Contains(sam, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(sam);
            }
        }

        return new ResolvedBinding(list.Name, "userList", null, null, null, null, null, [.. names]);
    }

    private static double Resolve(ParamValue value, IReadOnlyDictionary<string, double> parameters) => value switch
    {
        NumberValue n => n.Number,
        BoolValue b => b.Value ? 1 : 0,
        RefValue { Kind: "param" } r => parameters[r.Name],
        _ => 0,
    };

    private static void Shuffle(List<string> list, DeterministicRandom random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.NextInt32(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // ---------------------------------------------------------------- selectors

    private static bool Matches(object entity, AttributeTest test, ScenarioPlan plan, WorldModel world)
    {
        List<string> values = Values(entity, test.Path, world);
        switch (test.Operator)
        {
            case "eq":
                return values.Any(v => string.Equals(v, Text(test.Values[0], plan), StringComparison.OrdinalIgnoreCase));
            case "not":
                return !values.Any(v => string.Equals(v, Text(test.Values[0], plan), StringComparison.OrdinalIgnoreCase));
            case "in":
                return values.Any(v => test.Values.Any(t => string.Equals(v, Text(t, plan), StringComparison.OrdinalIgnoreCase)));
            case "exists":
                return (values.Count > 0) == (test.Values[0] is BoolValue { Value: true });
            case "contains":
                if (test.Path == "entitlements" && test.Values[0] is MapValue map)
                {
                    // Domain users hold the remote interactive logon right on remote desktop hosts only.
                    ParamValue? on = map.Get("on");
                    return on is RefValue { Kind: "binding" } r && plan.Binding(r.Name).Host?.Role == HostRole.RemoteDesktopHost;
                }

                return values.Any(v => string.Equals(v, Text(test.Values[0], plan), StringComparison.OrdinalIgnoreCase));
            case "gte":
            case "lte":
                return values.Any(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && test.Values[0] is NumberValue n && (test.Operator == "gte" ? d >= n.Number : d <= n.Number));
            default:
                return false;
        }
    }

    private static string Text(ParamValue value, ScenarioPlan plan) => value switch
    {
        TextValue t => t.Text,
        BoolValue b => b.Value ? "true" : "false",
        NumberValue n => n.Number.ToString("R", CultureInfo.InvariantCulture),
        RefValue { Kind: "binding" } r => plan.Binding(r.Name).Account?.SamAccountName ?? plan.Binding(r.Name).Host?.Name ?? string.Empty,
        _ => string.Empty,
    };

    private static List<string> Values(object entity, string path, WorldModel world)
    {
        if (entity is WorldHost host)
        {
            return path switch
            {
                "role" or "roles" => [host.Role.ToString()],
                "name" => [host.Name],
                "address" => [host.IpAddress],
                "os.product" => [host.OsProduct],
                "owner" => world.Accounts.Where(a => a.Workstation == host.Id).Select(a => a.SamAccountName).ToList(),
                _ => [],
            };
        }

        var account = (WorldAccount)entity;
        return path switch
        {
            "kind" => ["User"],
            "enabled" => ["true"],
            "owner" => [account.SamAccountName],
            "owner.department" or "department" => [account.Department],
            "administrator" => [account.IsAdministrator ? "true" : "false"],
            "hasStaleMobileDevice" => [account.HasStaleMobileDevice ? "true" : "false"],
            "password.strength" => [account.Password == PasswordPattern.SeasonYear ? "KnownWeak" : "Strong"],
            "entitlements" => ["SeRemoteInteractiveLogonRight"],
            _ => [],
        };
    }

    // ---------------------------------------------------------------- world modifications

    private static void Apply(WorldModification modification, ScenarioPlan plan, WorldModel world)
    {
        switch (modification.Kind)
        {
            case "natPortForward":
                world.RdpExposed = true;
                break;
            case "password":
                {
                    ParamValue? accountRef = modification.Change.Get("account");
                    if (accountRef is RefValue { Kind: "binding" } r && plan.Binding(r.Name).Account is { } account)
                    {
                        ImmutableArray<WorldAccount>.Builder updated = ImmutableArray.CreateBuilder<WorldAccount>();
                        foreach (WorldAccount existing in world.Accounts)
                        {
                            updated.Add(existing.Id == account.Id ? existing with { Password = PasswordPattern.SeasonYear } : existing);
                        }

                        world.Accounts = updated.ToImmutable();
                        plan.Add(new ResolvedBinding(r.Name, "account", null, world.Accounts.First(a => a.Id == account.Id), null, null, null, []));
                    }

                    break;
                }
        }
    }

    // ---------------------------------------------------------------- time

    private static SimInstant ResolveStart(StepDef step, ScenarioPlan plan, WorldModel world, SimInstant windowStart, SimInstant windowEnd, DeterministicRandom random)
    {
        TimeExpression at = step.At;
        switch (at.Kind)
        {
            case TimeExpressionKind.Anchor:
                return (at.AnchorEnd ? windowEnd : windowStart) + Seconds(at.OffsetSeconds);
            case TimeExpressionKind.DayLocal:
                {
                    (DateOnly date, _, _) = world.TimeZone.ToLocal(windowStart);
                    return InWindow(world, date.AddDays(at.Day), at.Local!, null, random);
                }

            default:
                {
                    StepResult after = plan.Steps[at.AfterStep!];
                    // A step inside another step's session is timed from that session's start; any other follows the end of the step it names.
                    SimInstant baseTime = (step.Within == at.AfterStep ? after.Start : after.End) + Seconds(at.Delay?.Sample(random) ?? 0);
                    if (at.Local is null)
                    {
                        return baseTime;
                    }

                    (DateOnly date, _, _) = world.TimeZone.ToLocal(baseTime);
                    return InWindow(world, date, at.Local, baseTime, random);
                }
        }
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));

    /// <summary>Finds a time inside a local window on or after <paramref name="date"/> (and not before <paramref name="notBefore"/>).</summary>
    private static SimInstant InWindow(WorldModel world, DateOnly date, LocalWindow window, SimInstant? notBefore, DeterministicRandom random)
    {
        for (int offset = 0; offset < 400; offset++)
        {
            DateOnly day = date.AddDays(offset);
            (double start, double end)? bounds = Bounds(world, day, window);
            if (bounds is null)
            {
                continue;
            }

            SimInstant midnight = world.TimeZone.ToUtc(day, TimeOnly.MinValue);
            SimInstant from = midnight + Seconds(bounds.Value.start);
            SimInstant to = midnight + Seconds(bounds.Value.end);
            if (notBefore is { } floor)
            {
                if (to <= floor)
                {
                    continue;
                }

                if (from < floor)
                {
                    from = floor;
                }
            }

            double span = (to - from).TotalSeconds;
            return from + Seconds(random.NextDouble() * Math.Max(span, 0));
        }

        throw new ScenarioPlanningException("VY3107", "No time inside the requested local window was found.");
    }

    private static (double Start, double End)? Bounds(WorldModel world, DateOnly day, LocalWindow window)
    {
        bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        bool holiday = world.Holidays?.IsHoliday(day) ?? false;
        bool workday = !weekend && !holiday;
        switch (window.Calendar)
        {
            case "businessHours":
                return workday ? (8 * 3600, 18 * 3600) : null;
            case "afterHours":
                return (18 * 3600, 30 * 3600);
            case "weekend":
                return weekend ? (0, 24 * 3600) : null;
            case "workdays":
                return workday ? (0, 24 * 3600) : null;
            default:
                {
                    double start = window.StartSeconds ?? 0;
                    double end = window.EndSeconds ?? 24 * 3600;
                    return end < start ? (start, end + (24 * 3600)) : (start, end);
                }
        }
    }

    // ---------------------------------------------------------------- noise

    private static void PlanNoise(ScenarioPlan plan, WorldModel world, ContentModelParts parts, SimulationEngine engine, RandomStreamKey stream, SimInstant windowStart, SimInstant windowEnd)
    {
        foreach (NoiseDef noise in plan.Definition.Noise)
        {
            var random = DeterministicRandom.Open(stream / "noise" / noise.Behavior);
            if (!random.NextBoolean(noise.Probability))
            {
                continue;
            }

            if (noise.Behavior != "benign.stale-mobile-credentials" || world.Accounts.All(a => !a.HasStaleMobileDevice))
            {
                continue;
            }

            WorldAccount owner = world.Accounts.First(a => a.HasStaleMobileDevice);
            string device = parts.Grammars["veyra.core/android-device-name"].Expand(random.Fork("device"));
            string address = world.MobileSubnetPrefix + random.NextInt32(20, 200).ToString(CultureInfo.InvariantCulture);
            plan.Add(new ResolvedBinding("_staleOwner", "account", null, owner, null, null, null, []));
            plan.Add(new ResolvedBinding("_staleDevice", "device", null, null, address, null, device, []));
            plan.Add(new ResolvedBinding("_helpdesk", "account", null, world.Accounts[0], null, null, null, []));
            (DateOnly first, _, _) = world.TimeZone.ToLocal(windowStart);
            int latestDay = Math.Max(0, (int)Math.Floor((windowEnd - windowStart).TotalDays) - 3);
            DateOnly day = first.AddDays(random.NextInt32(0, latestDay + 1));
            SimInstant start = InWindow(world, day, new LocalWindow(7 * 3600, 8.5 * 3600, null), null, random);
            AddNoiseStep(plan, engine, parts, stream, windowStart, windowEnd, "noise-stale-mobile", "benign.stale-mobile-credentials", "_staleDevice", start, [("account", new RefValue("binding", "_staleOwner")), ("days", new NumberValue(2)), ("activeFor", new NumberValue(10 * 3600))]);
            AddNoiseStep(plan, engine, parts, stream, windowStart, windowEnd, "noise-helpdesk-unlock", "benign.helpdesk.account-unlock", "_helpdesk", InWindow(world, day.AddDays(0), new LocalWindow(9 * 3600, 12 * 3600, null), null, random), [("account", new RefValue("binding", "_staleOwner")), ("days", new NumberValue(2)), ("callsPerDay", new NumberValue(3))]);
        }
    }

    private static void AddNoiseStep(ScenarioPlan plan, SimulationEngine engine, ContentModelParts parts, RandomStreamKey stream, SimInstant windowStart, SimInstant windowEnd, string id, string activityId, string actor, SimInstant start, (string Key, ParamValue Value)[] arguments)
    {
        Activity activity = ActivityCatalog.Find(activityId)!;
        var step = new StepDef(id, activityId, actor, new TimeExpression(TimeExpressionKind.Anchor, 0, null, null, null, false, 0), null, null, null, new MapValue([.. arguments.Select(a => new KeyValuePair<string, ParamValue>(a.Key, a.Value))]), [], []);
        RandomStreamKey stepStream = stream / "steps" / id;
        var context = new ActivityContext(plan, step, start, DeterministicRandom.Open(stepStream), engine, parts, windowStart, windowEnd, stepStream) { Label = activity.Label };
        plan.Add(activity.Plan(context));
    }
}
