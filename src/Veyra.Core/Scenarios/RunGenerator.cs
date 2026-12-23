using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Veyra.Core.Behaviors;
using Veyra.Core.Definitions;
using Veyra.Core.Environment;
using Veyra.Core.Platforms.Network;
using Veyra.Core.Platforms.Windows;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Core.Telemetry.Network;
using Veyra.Core.Telemetry.Windows;
using Veyra.Core.Time;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>Everything that determines a run. The same specification always produces the same records.</summary>
/// <param name="Seed">Root seed.</param>
/// <param name="ScenarioId">One of <see cref="ScenarioIds"/>.</param>
/// <param name="WindowStart">Start of the exported window (true UTC).</param>
/// <param name="Days">Length of the exported window in days (1 to 30).</param>
/// <param name="Employees">Number of employees (8 to 60).</param>
/// <param name="WarmUpDays">Simulated days before the window, discarded from output (0 to 14).</param>
/// <param name="PostureId">Sensor posture (<c>veyra.core/baseline-recommended</c>); null selects the blueprint's default.</param>
/// <param name="Parameters">Scenario parameter overrides (name and value); empty uses the scenario's defaults.</param>
/// <param name="AllowProjectedVersions">Allows a window that ends more than 90 days after a catalog's curated horizon (VY2101); the run is then labeled as using projected versions.</param>
public sealed record RunSpecification(ulong Seed, string ScenarioId, SimInstant WindowStart, int Days = 3, int Employees = 25, int WarmUpDays = 3, string? PostureId = null, ImmutableArray<ScenarioFact> Parameters = default, bool AllowProjectedVersions = false)
{
    /// <summary>
    /// Gets a value indicating whether background activity follows people's habits: their own arrival time, a lunch break,
    /// mistyped passwords and the odd sign-in on a colleague's computer. Off by default, and off gives the same records as before.
    /// </summary>
    public bool NaturalDays { get; init; }

    /// <summary>The blueprint identifier of Phase 1.</summary>
    public const string BlueprintId = "small-business";

    /// <summary>The content identifier of the Phase 1 blueprint.</summary>
    public const string BlueprintContentId = "veyra.core/small-business";
}

/// <summary>Ground truth and statistics of a finished run.</summary>
/// <param name="Specification">The specification that was run.</param>
/// <param name="WindowEnd">End of the window (exclusive).</param>
/// <param name="Facts">Scenario ground-truth facts.</param>
/// <param name="Organization">Name of the generated organization.</param>
/// <param name="DnsDomain">Active Directory DNS name.</param>
/// <param name="EngineItems">Number of scheduler items processed.</param>
/// <param name="Scenario">The scenario report: timeline, expectations, detections, questions and the resolved answer key.</param>
/// <param name="ProjectedCatalogs">Catalogs whose curated horizon the window passes by more than 90 days (only with <see cref="RunSpecification.AllowProjectedVersions"/>).</param>
public sealed record RunSummary(
    RunSpecification Specification,
    SimInstant WindowEnd,
    ImmutableArray<ScenarioFact> Facts,
    string Organization,
    string DnsDomain,
    long EngineItems,
    ScenarioReport Scenario,
    ImmutableArray<string> ProjectedCatalogs = default);

/// <summary>Generates a run: world, behaviors, scenario, sensors, ordered output.</summary>
public static class RunGenerator
{
    /// <summary>Gets the time zone rules of the Phase 1 blueprint's site.</summary>
    /// <param name="model">The compiled content.</param>
    /// <returns>The rules.</returns>
    public static TimeZoneRules HeadquartersTimeZone(ContentModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SmallBusinessGenerator.TimeZoneOf(model.Parts, RunSpecification.BlueprintContentId);
    }

    /// <summary>Gets the sensor posture a run uses when its specification names none.</summary>
    /// <param name="model">The compiled content.</param>
    /// <returns>The posture content identifier.</returns>
    public static string DefaultSensorPosture(ContentModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SmallBusinessGenerator.Blueprint(model.Parts, RunSpecification.BlueprintContentId).DefaultPosture;
    }

    /// <summary>Lists the sensor postures of the content pack.</summary>
    /// <param name="model">The compiled content.</param>
    /// <returns>Posture identifiers in ordinal order.</returns>
    public static ImmutableArray<string> SensorPostures(ContentModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. model.Parts.SensorPostures.Keys.Order(StringComparer.Ordinal)];
    }

    /// <summary>Runs the specification and writes records in final per-sink order to <paramref name="output"/>.</summary>
    /// <param name="specification">What to generate.</param>
    /// <param name="model">The compiled content pack.</param>
    /// <param name="output">Receives sinks and records.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The run summary.</returns>
    public static RunSummary Generate(RunSpecification specification, ContentModel model, ISimulationOutput output, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfLessThan(specification.Days, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(specification.Days, 30);
        ArgumentOutOfRangeException.ThrowIfLessThan(specification.WarmUpDays, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(specification.WarmUpDays, 14);

        ContentModelParts parts = model.Parts;
        var root = RandomStreamKey.Root(specification.Seed);
        SimInstant windowStart = specification.WindowStart;
        SimInstant windowEnd = windowStart + TimeSpan.FromDays(specification.Days);
        SimInstant simStart = windowStart - TimeSpan.FromDays(specification.WarmUpDays);

        ImmutableArray<string> projected = CheckHorizons(parts, windowEnd, specification.AllowProjectedVersions);
        WorldModel world = SmallBusinessGenerator.Generate(specification.Seed, specification.Employees, parts, RunSpecification.BlueprintContentId, windowStart);
        EnvironmentBlueprint blueprint = world.Blueprint!;
        string postureId = specification.PostureId ?? blueprint.DefaultPosture;
        if (!parts.SensorPostures.TryGetValue(postureId, out SensorPosture? posture))
        {
            throw new ArgumentException("Unknown sensor posture: " + postureId, nameof(specification));
        }

        PlatformProfile platform = parts.PlatformProfiles[blueprint.PlatformProfileId];
        var behaviors = BehaviorSet.From(parts, blueprint);

        var runtime = new WindowsRuntime(world, DeterministicRandom.Open(root / "runtime"), platform);
        var registry = new ActionRegistry();
        registry.Register(new InteractiveLogonHandler(runtime));
        registry.Register(new RdpConnectHandler(runtime));
        registry.Register(new RdpSessionStartHandler(runtime));
        registry.Register(new LogoffHandler(runtime));
        registry.Register(new StartProcessHandler(runtime));
        registry.Register(new ExitProcessHandler(runtime));
        registry.Register(new DirectoryAuthHandler(runtime));
        registry.Register(new ServiceTicketHandler(runtime));
        registry.Register(new AddDomainAdminHandler(runtime));
        registry.Register(new UnlockAccountHandler(runtime));
        registry.Register(new RebootHostHandler(runtime));
        registry.Register(new BootHostHandler());
        registry.Register(new SessionCommandHandler(runtime));
        registry.Register(new InstallServiceHandler(runtime));
        registry.Register(new ClearSecurityLogHandler(runtime));
        registry.Register(new CreateLocalAdministratorHandler(runtime));
        registry.Register(new BackgroundDnsHandler(runtime));
        registry.Register(new DnsLookupHandler(world, platform.EphemeralPortMin, platform.EphemeralPortMax));
        registry.Register(new InternetProbeHandler(world));

        ScenarioDefinition definition = parts.Scenarios.TryGetValue("veyra.core/" + specification.ScenarioId, out ScenarioDefinition? found) ? found : throw new ArgumentException("Unknown scenario: " + specification.ScenarioId, nameof(specification));
        var evaluator = new ScenarioEvaluator(output);
        var router = new TelemetryRouter(evaluator, windowStart, windowEnd);
        WireSensors(router, world, runtime, posture, parts, platform, root, simStart);
        var engine = new SimulationEngine(registry, router);

        Dictionary<string, string> overrides = specification.Parameters.IsDefaultOrEmpty ? [] : specification.Parameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        ScenarioPlan plan = ScenarioPlanner.Plan(definition, specification.ScenarioId, overrides, world, parts, engine, root, windowStart, windowEnd);
        evaluator.Configure(plan, world);
        evaluator.RequireObservable(posture, parts, world);

        (DateOnly firstDay, _, _) = world.TimeZone.ToLocal(simStart);
        (DateOnly lastDay, _, _) = world.TimeZone.ToLocal(windowEnd);
        for (DateOnly day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            DateOnly current = day;
            SimInstant at = BackgroundBehaviors.LocalAt(world, current, TimeSpan.Zero);
            if (at < simStart)
            {
                at = simStart;
            }

            engine.ScheduleCallback(at, planning => BackgroundBehaviors.PlanDay(planning, world, behaviors, current, root, simStart, specification.NaturalDays));
        }

        engine.Run(windowEnd, cancellation);
        ScenarioReport report = evaluator.BuildReport(definition, plan, world, postureId, posture, parts, windowStart, windowEnd);
        return new RunSummary(specification, windowEnd, report.Facts, world.OrganizationName, world.DnsDomain, engine.ProcessedItems, report, projected);
    }

    /// <summary>CT-4: a window that ends more than 90 days after a catalog's horizon needs <c>AllowProjectedVersions</c> (VY2101).</summary>
    private static ImmutableArray<string> CheckHorizons(ContentModelParts parts, SimInstant windowEnd, bool allowProjected)
    {
        EnvironmentBlueprint blueprint = parts.Blueprints[RunSpecification.BlueprintContentId];
        var end = DateOnly.FromDateTime(windowEnd.ToDateTimeUtc());
        ImmutableArray<string>.Builder past = ImmutableArray.CreateBuilder<string>();
        List<string> catalogs = [blueprint.WorkstationOsCatalog];
        foreach (HostBlueprint server in blueprint.Servers)
        {
            catalogs.Add(server.OsCatalog);
        }

        foreach (string id in catalogs.Distinct())
        {
            OsBuildCatalog catalog = parts.OsCatalogs[id];
            if (end > catalog.Horizon.AddDays(90))
            {
                if (!allowProjected)
                {
                    throw new ScenarioPlanningException("VY2101", $"The window ends on {end:yyyy-MM-dd}, more than 90 days after the curated horizon {catalog.Horizon:yyyy-MM-dd} of catalog {id}. Use a window that ends sooner, or allow projected versions (--allow-projected-versions); hosts then keep the newest curated builds.");
                }

                past.Add(id);
            }
        }

        return past.ToImmutable();
    }

    private static void WireSensors(TelemetryRouter router, WorldModel world, WindowsRuntime runtime, SensorPosture posture, ContentModelParts parts, PlatformProfile platform, RandomStreamKey root, SimInstant simStart)
    {
        uint nextSink = 0;
        var random = DeterministicRandom.Open(root / "wiring");
        foreach (WorldHost host in world.Hosts)
        {
            DeterministicRandom hostRandom = random.Fork("host/" + host.Name);
            HostClock clock = MakeClock(hostRandom, simStart, host.Role, platform);
            HostRuntime state = runtime.Host(host.Id);
            foreach (SensorProfile profile in posture.ProfilesFor(host.Role, parts.SensorProfiles))
            {
                switch (profile.Source)
                {
                    case SourceIds.DnsZeek:
                        {
                            SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "zeek-dns", SourceIds.DnsZeek, host.Name, "dns", 0));
                            router.AddNetworkSensor(new ZeekDnsSensor(clock, sink.Id), hostRandom.Fork("zeek"));
                            break;
                        }

                    case SourceIds.FirewallPfSense:
                        {
                            SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "pfsense-filterlog", SourceIds.FirewallPfSense, host.Name, "filterlog", 0));
                            router.AddNetworkSensor(new PfSenseSensor(host, clock, sink.Id, hostRandom.NextInt32(20000, 60000)), hostRandom.Fork("pfsense"));
                            break;
                        }

                    case SourceIds.WindowsSecurity:
                        {
                            AuditSettings a = profile.Audit!;
                            var policy = new WindowsAuditPolicy(a.LogonSuccess, a.LogonFailure, a.Logoff, a.SpecialLogon, a.CredentialValidation, a.KerberosAuthentication, a.AccountManagement, a.ProcessCreation, a.ProcessCommandLine);
                            SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "security", SourceIds.WindowsSecurity, host.Name, "Security", hostRandom.NextInt64(120_000, 9_000_000)));
                            router.AddHostSensor(host.Id, new WindowsSecuritySensor(host, world, clock, sink.Id, policy, state.LsassProcessId), hostRandom.Fork("security"));
                            break;
                        }

                    case SourceIds.WindowsSysmon:
                        {
                            SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "sysmon", SourceIds.WindowsSysmon, host.Name, "Microsoft-Windows-Sysmon/Operational", hostRandom.NextInt64(2_000, 400_000)));
                            router.AddHostSensor(host.Id, new SysmonSensor(host, world, clock, sink.Id, (uint)hostRandom.NextInt32(2000, 4000), profile.SysmonEvents), hostRandom.Fork("sysmon"));
                            break;
                        }

                    case SourceIds.WindowsSystem:
                        {
                            SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "system", SourceIds.WindowsSystem, host.Name, "System", hostRandom.NextInt64(20_000, 900_000)));
                            router.AddHostSensor(host.Id, new WindowsSystemSensor(host, clock, sink.Id, (uint)hostRandom.NextInt32(900, 1500)), hostRandom.Fork("system"));
                            break;
                        }

                    case SourceIds.WindowsTerminalServices:
                        {
                            SinkInfo rcm = router.AddSink(new SinkInfo(new SinkId(nextSink++), "ts-rcm", SourceIds.WindowsTerminalServices, host.Name, "Microsoft-Windows-TerminalServices-RemoteConnectionManager/Operational", hostRandom.NextInt64(500, 40_000)));
                            SinkInfo lsm = router.AddSink(new SinkInfo(new SinkId(nextSink++), "ts-lsm", SourceIds.WindowsTerminalServices, host.Name, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", hostRandom.NextInt64(500, 40_000)));
                            router.AddHostSensor(host.Id, new TerminalServicesSensor(host, clock, rcm.Id, lsm.Id, (uint)hostRandom.NextInt32(1000, 1800)), hostRandom.Fork("ts"));
                            break;
                        }
                }
            }
        }
    }

    private static HostClock MakeClock(DeterministicRandom random, SimInstant epoch, HostRole role, PlatformProfile platform)
    {
        // The domain controller is the time source; the rest drift a little around it.
        if (role == HostRole.DomainController)
        {
            return new HostClock(epoch, TimeSpan.Zero, 0);
        }

        var offset = TimeSpan.FromTicks((long)(platform.ClockOffsetSeconds.Sample(random) * TimeSpan.TicksPerSecond));
        return new HostClock(epoch, offset, platform.ClockDriftPpm.Sample(random));
    }
}
