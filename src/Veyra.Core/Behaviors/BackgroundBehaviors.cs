using System;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Definitions;
using Veyra.Core.Platforms.Network;
using Veyra.Core.Platforms.Windows;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Behaviors;

/// <summary>The behavior profiles a blueprint selects.</summary>
internal sealed record BehaviorSet(EmployeeBehavior Employee, RemoteWorkerBehavior RemoteWorker, ScannerBehavior Scanner, SystemBehavior System)
{
    public static BehaviorSet From(ContentModelParts parts, EnvironmentBlueprint blueprint) => new(
        parts.BehaviorProfiles[blueprint.EmployeeBehaviorId].Employee!,
        parts.BehaviorProfiles[blueprint.RemoteWorkerBehaviorId].RemoteWorker!,
        parts.BehaviorProfiles[blueprint.ScannerBehaviorId].Scanner!,
        parts.BehaviorProfiles[blueprint.SystemBehaviorId].System!);
}

/// <summary>Everyday activity that exists in every run: noise by construction. All parameters come from behavior profiles.</summary>
internal static class BackgroundBehaviors
{
    public static SimInstant LocalAt(WorldModel world, DateOnly date, TimeSpan timeOfDay)
    {
        TimeSpan clamped = timeOfDay >= TimeSpan.FromDays(1) ? TimeSpan.FromHours(23.99) : timeOfDay < TimeSpan.Zero ? TimeSpan.Zero : timeOfDay;
        return world.TimeZone.ToUtc(date, TimeOnly.FromTimeSpan(clamped));
    }

    public static CausalContext NewCause(PlanningContext planning, RandomStreamKey root, CausalLabel label = CausalLabel.Benign, string? scenario = null, string? step = null)
    {
        ActivityId activity = planning.NewActivity();
        return new CausalContext(activity, label, scenario, step, null, root / "activity" / (long)activity.Value);
    }

    /// <summary>Plans one local day of ordinary activity. Called from a day-start callback.</summary>
    public static void PlanDay(PlanningContext planning, WorldModel world, BehaviorSet behaviors, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        bool workday = date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !(world.Holidays?.IsHoliday(date) ?? false);
        if (workday)
        {
            foreach (WorldAccount account in world.Accounts)
            {
                if (account.Workstation is { } workstation)
                {
                    PlanWorkday(planning, world, behaviors.Employee, date, root, account, workstation, planFrom);
                }
            }

            if (world.RdpExposed)
            {
                PlanRemoteWorker(planning, world, behaviors.RemoteWorker, date, root, planFrom);
            }
        }

        PlanScanners(planning, world, behaviors.Scanner, date, root, planFrom);
        PlanServices(planning, world, behaviors.System, date, root, planFrom);
        if (date.DayOfWeek == behaviors.System.RebootDay)
        {
            PlanReboots(planning, world, behaviors.System, date, root, planFrom);
        }
    }

    private static void Schedule(PlanningContext planning, SimInstant at, SimInstant planFrom, ActionRequest request, CausalContext cause)
    {
        if (at >= planFrom)
        {
            planning.Schedule(at, request, cause);
        }
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));

    private static void PlanWorkday(PlanningContext planning, WorldModel world, EmployeeBehavior profile, DateOnly date, RandomStreamKey root, WorldAccount account, HostId workstation, SimInstant planFrom)
    {
        var random = DeterministicRandom.Open(root / "workday" / date.DayNumber / account.Id.Value);
        if (!random.NextBoolean(profile.WorkingDayAttendance))
        {
            return; // out of office
        }

        CausalContext cause = NewCause(planning, root);
        SimInstant logon = LocalAt(world, date, Seconds(profile.ArrivalLocal.Sample(random)));
        SimInstant logoff = logon + Seconds(profile.WorkDuration.Sample(random));
        if (random.NextBoolean(profile.PasswordTypoProbability))
        {
            Schedule(planning, logon, planFrom, new InteractiveLogonAction(workstation, account.SamAccountName, CredentialGuess.Wrong), cause);
            logon += TimeSpan.FromSeconds(random.NextInt32(8, 40));
        }

        Schedule(planning, logon, planFrom, new InteractiveLogonAction(workstation, account.SamAccountName, CredentialGuess.Correct), cause);

        foreach (LaunchSpec launch in profile.Launches)
        {
            if (random.NextBoolean(launch.ProbabilityPerDay))
            {
                TimeSpan lifetime = launch.Lifetime is { } l ? Seconds(l.Sample(random)) : TimeSpan.Zero;
                Schedule(planning, logon + Seconds(launch.StartAfterLogon.Sample(random)), planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.Launch, string.Empty, launch.Image, launch.Lifetime is null ? null : lifetime), cause);
            }
        }

        ImmutableArray<ExternalDestination> destinations = world.BrowseDestinations;
        double hours = (logoff - logon).TotalHours;
        int sessions = 0;
        for (int hour = 0; hour < (int)Math.Floor(hours); hour++)
        {
            sessions += profile.WebSessionsPerHour.SampleInt32(random);
        }

        TimeSpan span = logoff - logon - TimeSpan.FromMinutes(25);
        for (int s = 0; s < sessions && span > TimeSpan.Zero; s++)
        {
            SimInstant at = logon + TimeSpan.FromMinutes(3) + TimeSpan.FromTicks((long)(span.Ticks * random.NextDouble()));
            int pages = Math.Max(1, profile.PagesPerSession.SampleInt32(random));
            for (int p = 0; p < pages; p++)
            {
                string name = destinations[random.NextInt32(0, destinations.Length)].DomainName;
                Schedule(planning, at, planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.Browse, name, "chrome", null), cause);
                at += TimeSpan.FromSeconds(random.NextInt32(5, 45));
            }
        }

        Schedule(planning, logoff, planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.EndShift, string.Empty, string.Empty, null), cause);
    }

    private static void PlanRemoteWorker(PlanningContext planning, WorldModel world, RemoteWorkerBehavior profile, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        var random = DeterministicRandom.Open(root / "remote-worker" / date.DayNumber);
        if (!random.NextBoolean(profile.ProbabilityPerWorkday))
        {
            return;
        }

        CausalContext cause = NewCause(planning, root);
        SimInstant at = LocalAt(world, date, Seconds(profile.ArrivalLocal.Sample(random)));
        Schedule(
            planning,
            at,
            planFrom,
            new RdpConnectAction(world.RemoteDesktopServer.Id, world.RemoteWorkerAccount, CredentialGuess.Correct, world.RemoteWorkerAddress, "HOME-PC", ViaInternet: true, Seconds(profile.SessionLength.Sample(random)), DisconnectOnly: true),
            cause);
    }

    private static void PlanScanners(PlanningContext planning, WorldModel world, ScannerBehavior profile, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        var random = DeterministicRandom.Open(root / "scanners" / date.DayNumber);
        NetworkPlan network = world.Blueprint!.Network;
        int count = profile.ProbesPerDay.SampleInt32(random);
        for (int i = 0; i < count; i++)
        {
            string source = network.ScannerPrefix + random.NextInt32(network.ScannerMin, network.ScannerMax + 1).ToString(CultureInfo.InvariantCulture);
            int port = profile.Ports[random.NextInt32(0, profile.Ports.Length)];
            SimInstant at = LocalAt(world, date, TimeSpan.FromSeconds(random.NextInt32(0, 86399)));
            Schedule(planning, at, planFrom, new InternetProbeAction(source, port), NewCause(planning, root));
        }
    }

    private static void PlanServices(PlanningContext planning, WorldModel world, SystemBehavior profile, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        foreach (WorldHost host in world.Hosts)
        {
            if (host.Role is HostRole.Firewall or HostRole.NetworkSensor)
            {
                continue;
            }

            var random = DeterministicRandom.Open(root / "services" / date.DayNumber / host.Id.Value);
            CausalContext cause = NewCause(planning, root);
            foreach (ServiceLookup lookup in profile.Lookups)
            {
                double hour = random.NextDouble() * lookup.EveryHours;
                while (hour < 24)
                {
                    Schedule(planning, LocalAt(world, date, TimeSpan.FromHours(hour)), planFrom, new BackgroundDnsAction(host.Id, lookup.Name), cause);
                    hour += lookup.EveryHours;
                }
            }
        }
    }

    private static void PlanReboots(PlanningContext planning, WorldModel world, SystemBehavior profile, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        foreach (WorldHost host in world.Hosts)
        {
            if (host.Role is not (HostRole.DomainController or HostRole.RemoteDesktopServer))
            {
                continue;
            }

            var random = DeterministicRandom.Open(root / "reboot" / date.DayNumber / host.Id.Value);
            SimInstant at = LocalAt(world, date, Seconds(profile.RebootStartLocal.Sample(random)));
            Schedule(planning, at, planFrom, new RebootHostAction(host.Id, Seconds(profile.RebootDowntime.Sample(random))), NewCause(planning, root));
        }
    }
}
