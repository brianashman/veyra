using System;
using System.Collections.Immutable;
using System.Threading;
using Veyra.Core.Behaviors;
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
public sealed record RunSpecification(ulong Seed, string ScenarioId, SimInstant WindowStart, int Days = 3, int Employees = 25, int WarmUpDays = 3)
{
    /// <summary>The blueprint identifier of Phase 1.</summary>
    public const string BlueprintId = "small-business";
}

/// <summary>Ground truth and statistics of a finished run.</summary>
/// <param name="Specification">The specification that was run.</param>
/// <param name="WindowEnd">End of the window (exclusive).</param>
/// <param name="Facts">Scenario ground-truth facts.</param>
/// <param name="Organization">Name of the generated organization.</param>
/// <param name="DnsDomain">Active Directory DNS name.</param>
/// <param name="EngineItems">Number of scheduler items processed.</param>
public sealed record RunSummary(
    RunSpecification Specification,
    SimInstant WindowEnd,
    ImmutableArray<ScenarioFact> Facts,
    string Organization,
    string DnsDomain,
    long EngineItems);

/// <summary>Generates a run: world, behaviors, scenario, sensors, ordered output.</summary>
public static class RunGenerator
{
    /// <summary>Gets the time zone of the generated organization.</summary>
    public static Veyra.Core.Time.TimeZoneRules HeadquartersTimeZone => SmallBusinessGenerator.HeadquartersTimeZone;

    /// <summary>Runs the specification and writes records in final per-sink order to <paramref name="output"/>.</summary>
    /// <param name="specification">What to generate.</param>
    /// <param name="datasets">Curated tables loaded from content packs.</param>
    /// <param name="output">Receives sinks and records.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The run summary.</returns>
    public static RunSummary Generate(RunSpecification specification, WorldDatasets datasets, ISimulationOutput output, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(datasets);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfLessThan(specification.Days, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(specification.Days, 30);
        ArgumentOutOfRangeException.ThrowIfLessThan(specification.WarmUpDays, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(specification.WarmUpDays, 14);
        if (!ScenarioIds.All.Contains(specification.ScenarioId))
        {
            throw new ArgumentException("Unknown scenario: " + specification.ScenarioId, nameof(specification));
        }

        var root = RandomStreamKey.Root(specification.Seed);
        WorldModel world = SmallBusinessGenerator.Generate(specification.Seed, specification.Employees, datasets);
        SimInstant windowStart = specification.WindowStart;
        SimInstant windowEnd = windowStart + TimeSpan.FromDays(specification.Days);
        SimInstant simStart = windowStart - TimeSpan.FromDays(specification.WarmUpDays);

        var runtime = new WindowsRuntime(world, DeterministicRandom.Open(root / "runtime"));
        var registry = new ActionRegistry();
        registry.Register(new InteractiveLogonHandler(runtime));
        registry.Register(new RdpConnectHandler(runtime));
        registry.Register(new RdpSessionStartHandler(runtime));
        registry.Register(new LogoffHandler(runtime));
        registry.Register(new StartProcessHandler(runtime));
        registry.Register(new ExitProcessHandler(runtime));
        registry.Register(new DirectoryAuthHandler(runtime));
        registry.Register(new UnlockAccountHandler(runtime));
        registry.Register(new RebootHostHandler(runtime));
        registry.Register(new BootHostHandler());
        registry.Register(new SessionCommandHandler(runtime));
        registry.Register(new BackgroundDnsHandler(runtime));
        registry.Register(new DnsLookupHandler(world));
        registry.Register(new InternetProbeHandler(world));

        var router = new TelemetryRouter(output, windowStart, windowEnd);
        WireSensors(router, world, runtime, root, simStart);
        var engine = new SimulationEngine(registry, router);

        ImmutableArray<ScenarioFact> facts = new ScenarioPlanner(engine, world, root, windowStart, specification.Days, datasets).Plan(specification.ScenarioId);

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

            engine.ScheduleCallback(at, planning => BackgroundBehaviors.PlanDay(planning, world, current, root, simStart, phoneAndHelpdesk: false));
        }

        engine.Run(windowEnd, cancellation);
        return new RunSummary(specification, windowEnd, facts, world.OrganizationName, world.DnsDomain, engine.ProcessedItems);
    }

    private static void WireSensors(TelemetryRouter router, WorldModel world, WindowsRuntime runtime, RandomStreamKey root, SimInstant simStart)
    {
        uint nextSink = 0;
        var random = DeterministicRandom.Open(root / "wiring");
        foreach (WorldHost host in world.Hosts)
        {
            DeterministicRandom hostRandom = random.Fork("host/" + host.Name);
            if (host.Role == HostRole.NetworkSensor)
            {
                SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "zeek-dns", SourceIds.DnsZeek, host.Name, "dns", 0));
                router.AddNetworkSensor(new ZeekDnsSensor(MakeClock(hostRandom, simStart, host.Role), sink.Id), hostRandom.Fork("sensor"));
                continue;
            }

            if (host.Role == HostRole.Firewall)
            {
                SinkInfo sink = router.AddSink(new SinkInfo(new SinkId(nextSink++), "pfsense-filterlog", SourceIds.FirewallPfSense, host.Name, "filterlog", 0));
                router.AddNetworkSensor(new PfSenseSensor(host, MakeClock(hostRandom, simStart, host.Role), sink.Id, hostRandom.NextInt32(20000, 60000)), hostRandom.Fork("sensor"));
                continue;
            }

            HostClock clock = MakeClock(hostRandom, simStart, host.Role);
            HostRuntime state = runtime.Host(host.Id);
            WindowsAuditPolicy policy = host.Role switch
            {
                HostRole.DomainController => WindowsAuditPolicy.DomainControllerEnhanced,
                HostRole.RemoteDesktopServer => WindowsAuditPolicy.BaselineRecommended,
                _ => WindowsAuditPolicy.WindowsDefault,
            };

            SinkInfo security = router.AddSink(new SinkInfo(new SinkId(nextSink++), "security", SourceIds.WindowsSecurity, host.Name, "Security", hostRandom.NextInt64(120_000, 9_000_000)));
            router.AddHostSensor(host.Id, new WindowsSecuritySensor(host, world, clock, security.Id, policy, state.LsassProcessId), hostRandom.Fork("security"));
            SinkInfo sysmon = router.AddSink(new SinkInfo(new SinkId(nextSink++), "sysmon", SourceIds.WindowsSysmon, host.Name, "Microsoft-Windows-Sysmon/Operational", hostRandom.NextInt64(2_000, 400_000)));
            router.AddHostSensor(host.Id, new SysmonSensor(host, world, clock, sysmon.Id, (uint)hostRandom.NextInt32(2000, 4000)), hostRandom.Fork("sysmon"));
            SinkInfo system = router.AddSink(new SinkInfo(new SinkId(nextSink++), "system", SourceIds.WindowsSystem, host.Name, "System", hostRandom.NextInt64(20_000, 900_000)));
            router.AddHostSensor(host.Id, new WindowsSystemSensor(host, clock, system.Id, (uint)hostRandom.NextInt32(900, 1500)), hostRandom.Fork("system"));
            if (host.Role is HostRole.RemoteDesktopServer or HostRole.Workstation)
            {
                SinkInfo rcm = router.AddSink(new SinkInfo(new SinkId(nextSink++), "ts-rcm", SourceIds.WindowsTerminalServices, host.Name, "Microsoft-Windows-TerminalServices-RemoteConnectionManager/Operational", hostRandom.NextInt64(500, 40_000)));
                SinkInfo lsm = router.AddSink(new SinkInfo(new SinkId(nextSink++), "ts-lsm", SourceIds.WindowsTerminalServices, host.Name, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", hostRandom.NextInt64(500, 40_000)));
                router.AddHostSensor(host.Id, new TerminalServicesSensor(host, clock, rcm.Id, lsm.Id, (uint)hostRandom.NextInt32(1000, 1800)), hostRandom.Fork("ts"));
            }
        }
    }

    private static HostClock MakeClock(DeterministicRandom random, SimInstant epoch, HostRole role)
    {
        // The domain controller is the time source; the rest drift a little around it.
        if (role == HostRole.DomainController)
        {
            return new HostClock(epoch, TimeSpan.Zero, 0);
        }

        var offset = TimeSpan.FromMilliseconds(random.NextInt32(-1800, 1800));
        double drift = (random.NextDouble() - 0.5) * 30d;
        return new HostClock(epoch, offset, drift);
    }
}
