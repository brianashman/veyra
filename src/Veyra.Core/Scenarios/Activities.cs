using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Core.Definitions;
using Veyra.Core.Platforms.Windows;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>An activity of the catalog (scenario DSL §4.2). Activities are code; scenario files only select and parameterize them.</summary>
internal abstract class Activity
{
    public abstract string Id { get; }

    /// <summary>Gets the label of the records the activity causes.</summary>
    public abstract CausalLabel Label { get; }

    /// <summary>Gets the argument names a step may pass; any other name fails validation (VY1202).</summary>
    public abstract ImmutableArray<string> Parameters { get; }

    /// <summary>Gets the argument names a step must pass.</summary>
    public abstract ImmutableArray<string> Required { get; }

    /// <summary>Gets the kind of actor binding the activity needs: external, device, account or none.</summary>
    public abstract string ActorKind { get; }

    /// <summary>Gets the telemetry sources the activity's actions can produce.</summary>
    public abstract ImmutableArray<string> Produces { get; }

    public abstract StepResult Plan(ActivityContext context);

    protected static StepResult Result(ActivityContext context, SimInstant end, string outcome, params (string Key, string Value)[] outputs)
    {
        ImmutableDictionary<string, string>.Builder builder = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach ((string key, string value) in outputs)
        {
            builder[key] = value;
        }

        return new StepResult(context.Step, context.Label, context.Start, end < context.Start ? context.Start : end, outcome, builder.ToImmutable(), Skipped: false);
    }

    protected static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));

    protected static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The explicit activity registry. No reflection or assembly scanning.</summary>
internal static class ActivityCatalog
{
    private static readonly Dictionary<string, Activity> _all = Build();

    public static IReadOnlyCollection<string> Ids => _all.Keys;

    public static Activity? Find(string id) => _all.GetValueOrDefault(id);

    private static Dictionary<string, Activity> Build()
    {
        Activity[] activities =
        [
            new CredentialSprayActivity(),
            new KerberoastingActivity(),
            new OrdinaryTicketsActivity(),
            new DomainAdminActivity(),
            new RemoteSessionActivity("adversary.remote-session.rdp", CausalLabel.Malicious),
            new RemoteSessionActivity("benign.remote-session.rdp", CausalLabel.BenignSuspicious),
            new DiscoveryCommandsActivity("adversary.discovery.commands", CausalLabel.Malicious),
            new DiscoveryCommandsActivity("benign.discovery.commands", CausalLabel.BenignSuspicious),
            new StaleMobileCredentialsActivity(),
            new HelpdeskUnlockActivity(),
            new DnsBeaconActivity("adversary.command-and-control.dns-beacon", CausalLabel.Malicious),
            new DnsBeaconActivity("benign.software.update-check", CausalLabel.BenignSuspicious),
            new ServiceInstallActivity("adversary.persistence.service", CausalLabel.Malicious),
            new ServiceInstallActivity("benign.software.service-install", CausalLabel.BenignSuspicious),
            new LogClearActivity("adversary.defense-evasion.log-clear", CausalLabel.Malicious),
            new LogClearActivity("benign.maintenance.log-clear", CausalLabel.BenignSuspicious),
            new LocalAccountActivity("adversary.persistence.local-account", CausalLabel.Malicious),
            new LocalAccountActivity("benign.identity.local-account", CausalLabel.BenignSuspicious),
        ];
        var map = new Dictionary<string, Activity>(StringComparer.Ordinal);
        foreach (Activity activity in activities)
        {
            map.Add(activity.Id, activity);
        }

        return map;
    }
}

/// <summary>Paced password attempts over RDP with NLA from an external host; one weak account falls.</summary>
internal sealed class CredentialSprayActivity : Activity
{
    public override string Id => "adversary.credential-spray.rdp-nla";

    public override CausalLabel Label => CausalLabel.Malicious;

    public override ImmutableArray<string> Parameters { get; } = ["target", "users", "nights", "roundsPerNight", "passwordsPerRound", "roundInterval", "attemptInterval", "successOn"];

    public override ImmutableArray<string> Required { get; } = ["target", "users", "nights", "roundsPerNight"];

    public override string ActorKind => "external";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSecurity, SourceIdsText.Firewall, SourceIdsText.WindowsTerminalServices];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        ResolvedBinding attacker = context.Plan.Binding(context.Step.Actor);
        ImmutableArray<string> users = context.Args.Binding("users").Names;
        int nights = context.Args.Int("nights", 2);
        int roundsPerNight = context.Args.Int("roundsPerNight", 4);
        Distribution attemptInterval = context.Args.Dist("attemptInterval", Distribution.Uniform(18, 55));
        Distribution roundGap = context.Args.Dist("roundInterval", Distribution.Uniform(70 * 60, 80 * 60));
        MapValue? success = context.Args.Map("successOn");
        string? victim = success?.Get("account") is RefValue { Kind: "binding" } vr ? context.Plan.Binding(vr.Name).Account?.SamAccountName : null;
        int successNight = nights - 1;
        int successRound = Math.Min(1, roundsPerNight - 1);

        string clientProfile = ((ExternalBinding)context.Plan.Definition.Bindings.First(b => b.Name == context.Step.Actor)).ClientProfile;
        ActivityProfile? profile = context.Parts.ActivityProfiles.GetValueOrDefault("veyra.core/" + clientProfile);
        Distribution gapFromProfile = profile is not null && profile.Distributions.TryGetValue("roundGap", out Distribution? g) ? g : roundGap;
        Distribution intervalFromProfile = profile is not null && profile.Distributions.TryGetValue("attemptInterval", out Distribution? a) && !context.Args.Has("attemptInterval") ? a : attemptInterval;
        Distribution gap = context.Args.Has("roundInterval") ? roundGap : gapFromProfile;

        HashSet<string> done = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> distinct = new(StringComparer.OrdinalIgnoreCase);
        SimInstant last = context.Start;
        SimInstant? firstSuccess = null;
        int attempts = 0;
        for (int night = 0; night < nights; night++)
        {
            string clientName = ClientName(context, profile, night);
            SimInstant cursor = context.Start + TimeSpan.FromDays(night);
            for (int round = 0; round < roundsPerNight; round++)
            {
                List<string> order = [.. users];
                Shuffle(order, context.Random);
                foreach (string name in order)
                {
                    if (done.Contains(name))
                    {
                        continue;
                    }

                    cursor += Seconds(intervalFromProfile.Sample(context.Random));
                    bool hit = victim is not null && string.Equals(name, victim, StringComparison.OrdinalIgnoreCase) && night == successNight && round == successRound;
                    CausalContext cause = context.NewCause();
                    context.Schedule(
                        cursor,
                        new RdpConnectAction(target.Id, name, hit ? CredentialGuess.Correct : CredentialGuess.Wrong, attacker.Address!, clientName, ViaInternet: true, TimeSpan.FromSeconds(6), DisconnectOnly: false),
                        cause);
                    attempts++;
                    distinct.Add(name);
                    last = cursor;
                    if (hit)
                    {
                        done.Add(name);
                        firstSuccess ??= cursor;
                    }
                }

                cursor += Seconds(gap.Sample(context.Random));
            }
        }

        return Result(
            context,
            last,
            firstSuccess is null ? "exhausted" : "success",
            ("attempts", Number(attempts)),
            ("distinctUsernames", Number(distinct.Count)),
            ("firstSuccess", firstSuccess?.ToString() ?? string.Empty),
            ("lastAttempt", last.ToString()));
    }

    private static string ClientName(ActivityContext context, ActivityProfile? profile, int night)
    {
        if (profile is not null && profile.Text.TryGetValue("grammar:clientWorkstationName", out string? grammarId) && context.Parts.Grammars.TryGetValue(grammarId, out Veyra.Core.Text.Grammar? grammar))
        {
            return grammar.Expand(context.Random.Fork("client-name/" + night.ToString(CultureInfo.InvariantCulture)));
        }

        return "-";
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

/// <summary>An interactive RDP session with valid credentials, from the Internet or from a workstation.</summary>
internal sealed class RemoteSessionActivity : Activity
{
    private readonly string _id;
    private readonly CausalLabel _label;

    public RemoteSessionActivity(string id, CausalLabel label)
    {
        _id = id;
        _label = label;
    }

    public override string Id => _id;

    public override CausalLabel Label => _label;

    public override ImmutableArray<string> Parameters { get; } = ["target", "credential", "sessionLength", "source"];

    public override ImmutableArray<string> Required { get; } = ["target", "credential", "sessionLength"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSecurity, SourceIdsText.WindowsTerminalServices, SourceIdsText.Firewall];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        WorldAccount account = context.Args.Account("credential");
        TimeSpan length = Seconds(context.Args.Dist("sessionLength", Distribution.Fixed(900)).Sample(context.Random));
        ResolvedBinding actor = context.Plan.Binding(context.Step.Actor);
        string address;
        string clientName;
        bool viaInternet;
        if (context.Args.Has("source"))
        {
            WorldHost source = context.Args.Host("source");
            address = source.IpAddress;
            clientName = source.Name;
            viaInternet = false;
        }
        else
        {
            address = actor.SecondaryAddress ?? actor.Address ?? throw new InvalidOperationException("The actor has no address.");
            clientName = "-";
            viaInternet = true;
        }

        bool adversary = Label == CausalLabel.Malicious;
        context.Schedule(
            context.Start,
            new RdpConnectAction(target.Id, account.SamAccountName, CredentialGuess.Correct, address, clientName, viaInternet, length, DisconnectOnly: adversary),
            context.NewCause());
        return Result(context, context.Start + length + TimeSpan.FromSeconds(3), "success", ("account", account.SamAccountName), ("sourceAddress", address), ("sessionLength", Number((long)length.TotalSeconds)));
    }
}

/// <summary>A program left on a host asks for the same outside name at a steady interval.</summary>
internal sealed class DnsBeaconActivity : Activity
{
    private readonly string _id;
    private readonly CausalLabel _label;

    public DnsBeaconActivity(string id, CausalLabel label)
    {
        _id = id;
        _label = label;
    }

    public override string Id => _id;

    public override CausalLabel Label => _label;

    public override ImmutableArray<string> Parameters { get; } = ["target", "domain", "interval", "count"];

    public override ImmutableArray<string> Required { get; } = ["target", "domain", "count"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSysmon, SourceIdsText.DnsZeek];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        string domain = context.Args.Text("domain", "updates.example");
        int count = context.Args.Int("count", 12);
        Distribution interval = context.Args.Dist("interval", Distribution.Uniform(570, 630));
        CausalContext cause = context.NewCause();
        SimInstant at = context.Start;
        SimInstant last = context.Start;
        for (int i = 0; i < count; i++)
        {
            context.Schedule(at, new BackgroundDnsAction(target.Id, domain), cause);
            last = at;
            at += Seconds(Math.Max(1, interval.Sample(context.Random)));
        }

        return Result(context, last, "success", ("domain", domain), ("lookups", Number(count)));
    }
}

/// <summary>A sequence of built-in command-line tools typed in a session, with think time.</summary>
internal sealed class DiscoveryCommandsActivity : Activity
{
    private readonly string _id;
    private readonly CausalLabel _label;

    public DiscoveryCommandsActivity(string id, CausalLabel label)
    {
        _id = id;
        _label = label;
    }

    public override string Id => _id;

    public override CausalLabel Label => _label;

    public override ImmutableArray<string> Parameters { get; } = ["target", "account", "shell", "commands", "thinkTime"];

    public override ImmutableArray<string> Required { get; } = ["target", "account", "commands"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSysmon, SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        WorldAccount account = context.Args.Account("account");
        Distribution think = context.Args.Dist("thinkTime", Distribution.LogNormal(12, 0.7));
        SimInstant at = context.Start;
        string? first = null;
        int count = 0;
        CausalContext cause = context.NewCause();
        foreach (ParamValue item in context.Args.List("commands"))
        {
            if (item is not MapValue map || map.Get("tool") is not TextValue tool)
            {
                continue;
            }

            string args = map.Get("args") is TextValue a ? a.Text : string.Empty;
            string line = args.Length == 0 ? tool.Text : tool.Text + " " + args;
            first ??= line;
            context.Schedule(at, new SessionCommandAction(target.Id, account.SamAccountName, SessionCommand.RunCommand, line, tool.Text, null), cause);
            count++;
            at += Seconds(Math.Max(1.5, think.Sample(context.Random)));
        }

        return Result(context, at, "success", ("firstCommandLine", first ?? string.Empty), ("commandCount", Number(count)));
    }
}

/// <summary>A phone keeps authenticating with an old password over several days.</summary>
internal sealed class StaleMobileCredentialsActivity : Activity
{
    public override string Id => "benign.stale-mobile-credentials";

    public override CausalLabel Label => CausalLabel.BenignSuspicious;

    public override ImmutableArray<string> Parameters { get; } = ["account", "days", "retryInterval", "activeFor"];

    public override ImmutableArray<string> Required { get; } = ["account", "days"];

    public override string ActorKind => "device";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldAccount account = context.Args.Account("account");
        ResolvedBinding device = context.Plan.Binding(context.Step.Actor);
        int days = context.Args.Int("days", 2);
        Distribution retry = context.Args.Dist("retryInterval", Distribution.Uniform(240, 540));
        double activeSeconds = context.Args.Number("activeFor", 10 * 3600);
        SimInstant last = context.Start;
        int attempts = 0;
        for (int d = 0; d < days; d++)
        {
            SimInstant at = context.Start + TimeSpan.FromDays(d);
            SimInstant end = at + Seconds(activeSeconds);
            while (at < end)
            {
                context.Schedule(at, new DirectoryAuthAction(account.SamAccountName, CredentialGuess.Wrong, device.Address!, device.DeviceName!), context.NewCause());
                last = at;
                attempts++;
                at += Seconds(retry.Sample(context.Random));
            }
        }

        return Result(context, last, "success", ("attempts", Number(attempts)), ("firstAttempt", context.Start.ToString()), ("lastAttempt", last.ToString()));
    }
}

/// <summary>The help desk unlocks an account after calls from the employee.</summary>
internal sealed class HelpdeskUnlockActivity : Activity
{
    public override string Id => "benign.helpdesk.account-unlock";

    public override CausalLabel Label => CausalLabel.Benign;

    public override ImmutableArray<string> Parameters { get; } = ["account", "callsPerDay", "days", "spacing"];

    public override ImmutableArray<string> Required { get; } = ["account"];

    public override string ActorKind => "account";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldAccount target = context.Args.Account("account");
        WorldAccount helpdesk = context.Plan.Binding(context.Step.Actor).Account ?? throw new InvalidOperationException("The actor must be an account.");
        int calls = context.Args.Int("callsPerDay", 3);
        int days = context.Args.Int("days", 2);
        Distribution spacing = context.Args.Dist("spacing", Distribution.Uniform(50 * 60, 60 * 60));
        SimInstant last = context.Start;
        int total = 0;
        for (int d = 0; d < days; d++)
        {
            SimInstant at = context.Start + TimeSpan.FromDays(d);
            for (int c = 0; c < calls; c++)
            {
                context.Schedule(at, new UnlockAccountAction(target.SamAccountName, helpdesk.SamAccountName), context.NewCause());
                last = at;
                total++;
                at += Seconds(spacing.Sample(context.Random));
            }
        }

        return Result(context, last, "success", ("unlockAttempts", Number(total)), ("helpdeskAccount", helpdesk.SamAccountName));
    }
}

/// <summary>A new service is registered with sc.exe in an open session, so it comes back after every restart.</summary>
internal sealed class ServiceInstallActivity : Activity
{
    private readonly string _id;
    private readonly CausalLabel _label;

    public ServiceInstallActivity(string id, CausalLabel label)
    {
        _id = id;
        _label = label;
    }

    public override string Id => _id;

    public override CausalLabel Label => _label;

    public override ImmutableArray<string> Parameters { get; } = ["target", "account", "serviceName", "imagePath"];

    public override ImmutableArray<string> Required { get; } = ["target", "account", "serviceName", "imagePath"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSysmon, SourceIdsText.WindowsSecurity, SourceIdsText.WindowsSystem];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        WorldAccount account = context.Args.Account("account");
        string name = context.Args.Text("serviceName", "svc");
        string path = context.Args.Text("imagePath", "");
        string line = $"sc create {name} binPath= \"{path}\" start= auto";
        CausalContext cause = context.NewCause();
        context.Schedule(context.Start, new SessionCommandAction(target.Id, account.SamAccountName, SessionCommand.RunCommand, line, "sc", null), cause);

        // Long enough for a shell to open first when the session has none yet.
        SimInstant installed = context.Start + TimeSpan.FromSeconds(3);
        context.Schedule(installed, new InstallServiceAction(target.Id, account.SamAccountName, name, path), cause);
        return Result(context, installed, "success", ("serviceName", name), ("imagePath", path), ("commandLine", line));
    }
}

/// <summary>A new local administrator, made with the built-in commands from a session.</summary>
internal sealed class LocalAccountActivity : Activity
{
    private readonly string _id;
    private readonly CausalLabel _label;

    public LocalAccountActivity(string id, CausalLabel label)
    {
        _id = id;
        _label = label;
    }

    public override string Id => _id;

    public override CausalLabel Label => _label;

    public override ImmutableArray<string> Parameters { get; } = ["target", "account", "userName"];

    public override ImmutableArray<string> Required { get; } = ["target", "account", "userName"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSysmon, SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        WorldAccount account = context.Args.Account("account");
        string name = context.Args.Text("userName", "svc");
        CausalContext cause = context.NewCause();
        context.Schedule(context.Start, new SessionCommandAction(target.Id, account.SamAccountName, SessionCommand.RunCommand, $"net user {name} * /add", "net", null), cause);

        // Long enough for a shell to open first when the session has none yet.
        SimInstant made = context.Start + TimeSpan.FromSeconds(9);
        // A local account's identifier belongs to the machine, not to the domain.
        string sid = "S-1-5-21-" + string.Join('-', Enumerable.Range(0, 3).Select(_ => Number(context.Random.NextInt32(100000000, 999999999)))) + "-" + Number(context.Random.NextInt32(1001, 1100));
        context.Schedule(made, new CreateLocalAdministratorAction(target.Id, account.SamAccountName, name, sid, Grouped: false), cause);
        SimInstant grouped = made + TimeSpan.FromSeconds(6);
        context.Schedule(grouped, new SessionCommandAction(target.Id, account.SamAccountName, SessionCommand.RunCommand, $"net localgroup Administrators {name} /add", "net", null), cause);
        context.Schedule(grouped + TimeSpan.FromSeconds(1), new CreateLocalAdministratorAction(target.Id, account.SamAccountName, name, sid, Grouped: true), cause);
        return Result(context, grouped, "success", ("userName", name));
    }
}

/// <summary>The Security log is emptied with the built-in command from a session.</summary>
internal sealed class LogClearActivity : Activity
{
    private readonly string _id;
    private readonly CausalLabel _label;

    public LogClearActivity(string id, CausalLabel label)
    {
        _id = id;
        _label = label;
    }

    public override string Id => _id;

    public override CausalLabel Label => _label;

    public override ImmutableArray<string> Parameters { get; } = ["target", "account"];

    public override ImmutableArray<string> Required { get; } = ["target", "account"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSysmon, SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        WorldAccount account = context.Args.Account("account");
        CausalContext cause = context.NewCause();
        context.Schedule(context.Start, new SessionCommandAction(target.Id, account.SamAccountName, SessionCommand.RunCommand, "wevtutil cl Security", "wevtutil", null), cause);

        // Long enough for a shell to open first when the session has none yet.
        SimInstant cleared = context.Start + TimeSpan.FromSeconds(9);
        context.Schedule(cleared, new ClearSecurityLogAction(target.Id, account.SamAccountName), cause);
        return Result(context, cleared, "success");
    }
}

/// <summary>Source identifiers that activities declare they can produce.</summary>
internal static class SourceIdsText
{
    public const string WindowsSecurity = "windows.security";
    public const string WindowsSysmon = "windows.sysmon";
    public const string WindowsSystem = "windows.system";
    public const string WindowsTerminalServices = "windows.terminalservices";
    public const string Firewall = "firewall.pfsense";
    public const string DnsZeek = "dns.zeek";
}
