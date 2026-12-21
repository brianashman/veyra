using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Behaviors;
using Veyra.Core.Definitions;
using Veyra.Core.Platforms.Windows;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>Stable identifiers of the Phase 1 scenarios.</summary>
public static class ScenarioIds
{
    /// <summary>Exposed RDP password spray against the small-business blueprint.</summary>
    public const string RdpPasswordSpray = "rdp-password-spray";

    /// <summary>Benign twin: a phone with a stale password locks an account out.</summary>
    public const string StaleMobileLockouts = "stale-mobile-lockouts";

    /// <summary>Benign false positive: an administrator troubleshoots with discovery commands.</summary>
    public const string AdminDiscovery = "admin-discovery-troubleshooting";

    /// <summary>Gets all Phase 1 scenario identifiers.</summary>
    public static ImmutableArray<string> All { get; } = [RdpPasswordSpray, StaleMobileLockouts, AdminDiscovery];
}

/// <summary>A ground-truth fact of a scenario: a key and a value used for answer keys and validation.</summary>
/// <param name="Key">Stable fact key.</param>
/// <param name="Value">Fact value.</param>
public sealed record ScenarioFact(string Key, string Value);

internal sealed class ScenarioPlanner
{
    private readonly SimulationEngine _engine;
    private readonly WorldModel _world;
    private readonly RandomStreamKey _root;
    private readonly SimInstant _windowStart;
    private readonly int _days;
    private readonly ContentModelParts _parts;
    private readonly List<ScenarioFact> _facts = [];

    public ScenarioPlanner(SimulationEngine engine, WorldModel world, RandomStreamKey root, SimInstant windowStart, int days, ContentModelParts parts)
    {
        _parts = parts;
        _engine = engine;
        _world = world;
        _root = root;
        _windowStart = windowStart;
        _days = days;
    }

    public ImmutableArray<ScenarioFact> Plan(string scenarioId)
    {
        switch (scenarioId)
        {
            case ScenarioIds.RdpPasswordSpray:
                PlanSpray();
                break;
            case ScenarioIds.StaleMobileLockouts:
                PlanStaleMobile();
                break;
            case ScenarioIds.AdminDiscovery:
                PlanAdminDiscovery();
                break;
            default:
                throw new ArgumentException("Unknown scenario: " + scenarioId, nameof(scenarioId));
        }

        return [.. _facts];
    }

    private SimInstant ScenarioTime(TimeSpan timeOfDay)
    {
        (DateOnly date, _, _) = _world.TimeZone.ToLocal(_windowStart);
        DateOnly day = date.AddDays(_days >= 3 ? 1 : 0);
        SimInstant at = BackgroundBehaviors.LocalAt(_world, day, timeOfDay);
        return at < _windowStart + TimeSpan.FromMinutes(10) ? _windowStart + TimeSpan.FromMinutes(10) : at;
    }

    private CausalContext Cause(CausalLabel label, string scenario, string step)
    {
        ActivityId activity = _engine.NewActivity();
        return new CausalContext(activity, label, scenario, step, null, _root / "scenario" / (long)activity.Value);
    }

    private static string Iso(SimInstant instant) => instant.ToString();

    private void PlanSpray()
    {
        string id = ScenarioIds.RdpPasswordSpray;
        var random = DeterministicRandom.Open(_root / "spray");
        string sprayer = _world.AdversaryAddresses[0];
        string operatorAddress = _world.AdversaryAddresses[1];
        string workstationName = "WIN-" + random.NextInt64(0x10000000, 0x7FFFFFFF).ToString("X", CultureInfo.InvariantCulture);
        HostId rds = _world.RemoteDesktopServer.Id;

        List<string> targets = [];
        foreach (WorldAccount account in _world.Accounts)
        {
            if (!account.IsAdministrator && account.SamAccountName != _world.RemoteWorkerAccount)
            {
                targets.Add(account.SamAccountName);
            }
        }

        targets.AddRange(_parts.Datasets.Lists[_world.Blueprint!.Datasets["sprayAccountNames"]]);
        SimInstant at = ScenarioTime(TimeSpan.FromMinutes(90 + random.NextInt32(0, 20)));
        SimInstant first = at;
        SimInstant last = at;
        int attempts = 0;
        string? compromised = null;
        SimInstant compromisedAt = default;
        HashSet<string> done = new(StringComparer.OrdinalIgnoreCase);
        const int Rounds = 3;
        for (int round = 0; round < Rounds; round++)
        {
            Shuffle(targets, random);
            SimInstant cursor = at;
            foreach (string name in targets)
            {
                if (done.Contains(name))
                {
                    continue;
                }

                cursor += TimeSpan.FromSeconds(random.NextInt32(18, 55));
                WorldAccount? account = _world.FindAccount(name);
                bool hit = round == 1 && account is { Password: PasswordPattern.SeasonYear };
                CausalContext cause = Cause(CausalLabel.Malicious, id, hit ? "credential-success" : "password-guess");
                _engine.ScheduleAction(
                    cursor,
                    new RdpConnectAction(rds, name, hit ? CredentialGuess.Correct : CredentialGuess.Wrong, sprayer, workstationName, ViaInternet: true, TimeSpan.FromSeconds(6), DisconnectOnly: false),
                    cause);
                attempts++;
                last = cursor;
                if (hit)
                {
                    done.Add(name);
                    if (compromised is null)
                    {
                        compromised = name;
                        compromisedAt = cursor;
                    }
                }
            }

            at = cursor + TimeSpan.FromMinutes(70 + random.NextInt32(0, 10));
        }

        if (compromised is not null)
        {
            SimInstant session = compromisedAt + TimeSpan.FromMinutes(random.NextInt32(25, 50));
            CausalContext login = Cause(CausalLabel.Malicious, id, "interactive-login");
            _engine.ScheduleAction(session, new RdpConnectAction(rds, compromised, CredentialGuess.Correct, operatorAddress, workstationName, ViaInternet: true, TimeSpan.FromMinutes(random.NextInt32(12, 25)), DisconnectOnly: true), login);
            string[] commands = ["whoami", "hostname", "ipconfig /all", "net user", "systeminfo"];
            string[] images = ["whoami", "hostname", "ipconfig", "net", "systeminfo"];
            SimInstant t = session + TimeSpan.FromSeconds(25);
            CausalContext discovery = Cause(CausalLabel.Malicious, id, "discovery");
            for (int i = 0; i < 4; i++)
            {
                t += TimeSpan.FromSeconds(random.NextInt32(12, 70));
                _engine.ScheduleAction(t, new SessionCommandAction(rds, compromised, SessionCommand.RunCommand, commands[i], images[i], null), discovery);
            }

            _facts.Add(new ScenarioFact("compromised_account", compromised));
            _facts.Add(new ScenarioFact("first_success", Iso(compromisedAt)));
            _facts.Add(new ScenarioFact("operator_session_start", Iso(session)));
            _facts.Add(new ScenarioFact("operator_address", operatorAddress));
        }

        _facts.Add(new ScenarioFact("source_address", sprayer));
        _facts.Add(new ScenarioFact("target_host", _world.RemoteDesktopServer.Name));
        _facts.Add(new ScenarioFact("spray_start", Iso(first)));
        _facts.Add(new ScenarioFact("spray_end", Iso(last)));
        _facts.Add(new ScenarioFact("attempt_count", attempts.ToString(CultureInfo.InvariantCulture)));
        _facts.Add(new ScenarioFact("technique", "T1110.003"));
    }

    private void PlanStaleMobile()
    {
        string id = ScenarioIds.StaleMobileLockouts;
        var random = DeterministicRandom.Open(_root / "stale-mobile");
        WorldAccount? owner = null;
        foreach (WorldAccount account in _world.Accounts)
        {
            if (account.HasStaleMobileDevice)
            {
                owner = account;
            }
        }

        if (owner is null)
        {
            throw new InvalidOperationException("The world has no account with a stale mobile device.");
        }

        string phone = _world.MobileSubnetPrefix + random.NextInt32(20, 200).ToString(CultureInfo.InvariantCulture);
        string deviceName = "ANDROID-" + random.NextInt64(0x1000000, 0xFFFFFFF).ToString("x", CultureInfo.InvariantCulture);
        (DateOnly date, _, _) = _world.TimeZone.ToLocal(ScenarioTime(TimeSpan.Zero));
        int days = Math.Max(1, Math.Min(_days - 1, 2));
        SimInstant first = default;
        int unlocks = 0;
        for (int d = 0; d < days; d++)
        {
            DateOnly day = date.AddDays(d);
            SimInstant at = BackgroundBehaviors.LocalAt(_world, day, TimeSpan.FromMinutes(7 * 60 + random.NextInt32(0, 90)));
            SimInstant end = BackgroundBehaviors.LocalAt(_world, day, TimeSpan.FromHours(18));
            if (at < _windowStart)
            {
                at = _windowStart + TimeSpan.FromMinutes(5);
            }

            if (first == default)
            {
                first = at;
            }

            while (at < end)
            {
                _engine.ScheduleAction(
                    at,
                    new DirectoryAuthAction(owner.SamAccountName, CredentialGuess.Wrong, phone, deviceName),
                    Cause(CausalLabel.BenignSuspicious, id, "stale-credential-retry"));
                at += TimeSpan.FromSeconds(random.NextInt32(240, 540));
            }

            SimInstant helpdesk = BackgroundBehaviors.LocalAt(_world, day, TimeSpan.FromMinutes(9 * 60 + random.NextInt32(0, 240)));
            for (int u = 0; u < 3; u++)
            {
                _engine.ScheduleAction(
                    helpdesk + TimeSpan.FromMinutes(u * 55),
                    new UnlockAccountAction(owner.SamAccountName, _world.Accounts[0].SamAccountName),
                    Cause(CausalLabel.Benign, id, "helpdesk-unlock"));
                unlocks++;
            }
        }

        _facts.Add(new ScenarioFact("affected_account", owner.SamAccountName));
        _facts.Add(new ScenarioFact("device_address", phone));
        _facts.Add(new ScenarioFact("device_name", deviceName));
        _facts.Add(new ScenarioFact("onset", Iso(first)));
        _facts.Add(new ScenarioFact("helpdesk_unlock_attempts", unlocks.ToString(CultureInfo.InvariantCulture)));
        _facts.Add(new ScenarioFact("root_cause", "stale-password-on-mobile-device"));
    }

    private void PlanAdminDiscovery()
    {
        string id = ScenarioIds.AdminDiscovery;
        var random = DeterministicRandom.Open(_root / "admin-discovery");
        WorldAccount admin = _world.Accounts[0];
        WorldHost workstation = _world.GetHost(admin.Workstation!.Value);
        SimInstant at = ScenarioTime(TimeSpan.FromMinutes(10 * 60 + random.NextInt32(0, 240)));
        HostId rds = _world.RemoteDesktopServer.Id;
        _engine.ScheduleAction(
            at,
            new RdpConnectAction(rds, admin.SamAccountName, CredentialGuess.Correct, workstation.IpAddress, workstation.Name, ViaInternet: false, TimeSpan.FromMinutes(random.NextInt32(35, 60)), DisconnectOnly: false),
            Cause(CausalLabel.BenignSuspicious, id, "admin-remote-session"));
        (string Line, string Image)[] steps =
        [
            ("ipconfig /all", "ipconfig"),
            ("nslookup " + _world.DomainController.Fqdn, "nslookup"),
            ("nltest /dc_list:" + _world.DnsDomain, "nltest"),
            ("whoami /all", "whoami"),
            ("net user /domain", "net"),
            ("net group \"Domain Admins\" /domain", "net"),
            ("ping " + _world.DomainController.Name, "ping"),
            ("systeminfo", "systeminfo"),
        ];
        SimInstant t = at + TimeSpan.FromSeconds(30);
        CausalContext cause = Cause(CausalLabel.BenignSuspicious, id, "troubleshooting-commands");
        foreach ((string line, string image) in steps)
        {
            t += TimeSpan.FromSeconds(random.NextInt32(25, 240));
            _engine.ScheduleAction(t, new SessionCommandAction(rds, admin.SamAccountName, SessionCommand.RunCommand, line, image, null), cause);
        }

        _facts.Add(new ScenarioFact("administrator_account", admin.SamAccountName));
        _facts.Add(new ScenarioFact("source_host", workstation.Name));
        _facts.Add(new ScenarioFact("target_host", _world.RemoteDesktopServer.Name));
        _facts.Add(new ScenarioFact("session_start", Iso(at)));
        _facts.Add(new ScenarioFact("commands_end", Iso(t)));
        _facts.Add(new ScenarioFact("root_cause", "approved-administrative-troubleshooting"));
    }

    private static void Shuffle(List<string> list, DeterministicRandom random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.NextInt32(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
