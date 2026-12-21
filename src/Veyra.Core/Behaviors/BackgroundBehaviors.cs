using System;
using System.Collections.Immutable;
using Veyra.Core.Platforms.Network;
using Veyra.Core.Platforms.Windows;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Behaviors;

/// <summary>Everyday activity that exists in every run: noise by construction.</summary>
internal static class BackgroundBehaviors
{
    public static SimInstant LocalAt(WorldModel world, DateOnly date, TimeSpan timeOfDay)
    {
        TimeSpan clamped = timeOfDay >= TimeSpan.FromDays(1) ? TimeSpan.FromHours(23.99) : timeOfDay;
        return world.TimeZone.ToUtc(date, TimeOnly.FromTimeSpan(clamped));
    }

    public static CausalContext NewCause(PlanningContext planning, RandomStreamKey root, CausalLabel label = CausalLabel.Benign, string? scenario = null, string? step = null)
    {
        ActivityId activity = planning.NewActivity();
        return new CausalContext(activity, label, scenario, step, null, root / "activity" / (long)activity.Value);
    }

    /// <summary>Plans one local day of ordinary activity. Called from a day-start callback.</summary>
    public static void PlanDay(PlanningContext planning, WorldModel world, DateOnly date, RandomStreamKey root, SimInstant planFrom, bool phoneAndHelpdesk)
    {
        _ = phoneAndHelpdesk;
        bool weekday = date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        foreach (WorldAccount account in world.Accounts)
        {
            if (weekday && account.Workstation is { } workstation)
            {
                PlanWorkday(planning, world, date, root, account, workstation, planFrom);
            }
        }

        if (weekday)
        {
            PlanRemoteWorker(planning, world, date, root, planFrom);
        }

        PlanScanners(planning, world, date, root, planFrom);
        PlanServices(planning, world, date, root, planFrom);
        if (date.DayOfWeek == DayOfWeek.Sunday)
        {
            PlanReboots(planning, world, date, root, planFrom);
        }
    }

    private static void Schedule(PlanningContext planning, SimInstant at, SimInstant planFrom, ActionRequest request, CausalContext cause)
    {
        if (at >= planFrom)
        {
            planning.Schedule(at, request, cause);
        }
    }

    private static void PlanWorkday(PlanningContext planning, WorldModel world, DateOnly date, RandomStreamKey root, WorldAccount account, HostId workstation, SimInstant planFrom)
    {
        var random = DeterministicRandom.Open(root / "workday" / date.DayNumber / account.Id.Value);
        if (random.NextBoolean(0.04))
        {
            return; // out of office
        }

        CausalContext cause = NewCause(planning, root);
        SimInstant logon = LocalAt(world, date, TimeSpan.FromMinutes(8 * 60 + 5 + random.NextInt32(0, 55)));
        SimInstant logoff = LocalAt(world, date, TimeSpan.FromMinutes(16 * 60 + 35 + random.NextInt32(0, 70)));
        if (random.NextBoolean(0.035))
        {
            Schedule(planning, logon, planFrom, new InteractiveLogonAction(workstation, account.SamAccountName, CredentialGuess.Wrong), cause);
            logon += TimeSpan.FromSeconds(random.NextInt32(8, 40));
        }

        Schedule(planning, logon, planFrom, new InteractiveLogonAction(workstation, account.SamAccountName, CredentialGuess.Correct), cause);
        Schedule(planning, logon + TimeSpan.FromSeconds(40), planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.Launch, string.Empty, "outlook", null), cause);

        int browses = random.NextInt32(25, 70);
        TimeSpan span = logoff - logon - TimeSpan.FromMinutes(20);
        ImmutableArray<ExternalDestination> destinations = world.BrowseDestinations;
        for (int i = 0; i < browses; i++)
        {
            SimInstant at = logon + TimeSpan.FromMinutes(3) + TimeSpan.FromTicks((long)(span.Ticks * random.NextDouble()));
            string name = destinations[random.NextInt32(0, destinations.Length)].DomainName;
            Schedule(planning, at, planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.Browse, name, "chrome", null), cause);
        }

        if (random.NextBoolean(0.5))
        {
            SimInstant at = logon + TimeSpan.FromMinutes(random.NextInt32(30, 300));
            Schedule(planning, at, planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.Launch, string.Empty, random.NextBoolean(0.5) ? "excel" : "winword", TimeSpan.FromMinutes(random.NextInt32(10, 90))), cause);
        }

        Schedule(planning, logoff, planFrom, new SessionCommandAction(workstation, account.SamAccountName, SessionCommand.EndShift, string.Empty, string.Empty, null), cause);
    }

    private static void PlanRemoteWorker(PlanningContext planning, WorldModel world, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        var random = DeterministicRandom.Open(root / "remote-worker" / date.DayNumber);
        if (!random.NextBoolean(0.6))
        {
            return;
        }

        CausalContext cause = NewCause(planning, root);
        SimInstant at = LocalAt(world, date, TimeSpan.FromMinutes(8 * 60 + 20 + random.NextInt32(0, 70)));
        Schedule(
            planning,
            at,
            planFrom,
            new RdpConnectAction(world.RemoteDesktopServer.Id, world.RemoteWorkerAccount, CredentialGuess.Correct, world.RemoteWorkerAddress, "HOME-PC", ViaInternet: true, TimeSpan.FromMinutes(random.NextInt32(150, 420)), DisconnectOnly: true), cause);
    }

    private static void PlanScanners(PlanningContext planning, WorldModel world, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        var random = DeterministicRandom.Open(root / "scanners" / date.DayNumber);
        int[] ports = [22, 23, 80, 443, 445, 1433, 3306, 3389, 5900, 8080, 21, 25];
        int count = random.NextInt32(25, 70);
        for (int i = 0; i < count; i++)
        {
            string source = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"192.0.2.{random.NextInt32(130, 250)}");
            int port = ports[random.NextInt32(0, ports.Length)];
            SimInstant at = LocalAt(world, date, TimeSpan.FromSeconds(random.NextInt32(0, 86399)));
            Schedule(planning, at, planFrom, new InternetProbeAction(source, port), NewCause(planning, root));
        }
    }

    private static void PlanServices(PlanningContext planning, WorldModel world, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        foreach (WorldHost host in world.Hosts)
        {
            if (host.Role is HostRole.Firewall or HostRole.NetworkSensor)
            {
                continue;
            }

            var random = DeterministicRandom.Open(root / "services" / date.DayNumber / host.Id.Value);
            CausalContext cause = NewCause(planning, root);
            for (int hour = random.NextInt32(0, 6); hour < 24; hour += 6)
            {
                Schedule(planning, LocalAt(world, date, TimeSpan.FromSeconds(hour * 3600 + random.NextInt32(0, 3000))), planFrom, new BackgroundDnsAction(host.Id, "time.windows.com"), cause);
            }

            for (int hour = random.NextInt32(0, 4); hour < 24; hour += 4)
            {
                Schedule(planning, LocalAt(world, date, TimeSpan.FromSeconds(hour * 3600 + random.NextInt32(0, 3000))), planFrom, new BackgroundDnsAction(host.Id, "ctldl.windowsupdate.com"), cause);
            }

            Schedule(planning, LocalAt(world, date, TimeSpan.FromSeconds(random.NextInt32(0, 86000))), planFrom, new BackgroundDnsAction(host.Id, "settings-win.data.microsoft.com"), cause);
        }
    }

    private static void PlanReboots(PlanningContext planning, WorldModel world, DateOnly date, RandomStreamKey root, SimInstant planFrom)
    {
        foreach (WorldHost host in world.Hosts)
        {
            if (host.Role is HostRole.Firewall or HostRole.NetworkSensor or HostRole.Workstation)
            {
                continue;
            }

            var random = DeterministicRandom.Open(root / "reboot" / date.DayNumber / host.Id.Value);
            SimInstant at = LocalAt(world, date, TimeSpan.FromMinutes(180 + random.NextInt32(0, 90)));
            Schedule(planning, at, planFrom, new RebootHostAction(host.Id, TimeSpan.FromSeconds(random.NextInt32(70, 200))), NewCause(planning, root));
        }
    }
}
