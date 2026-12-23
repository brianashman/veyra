using System;
using System.Collections.Immutable;
using System.Linq;
using Veyra.Core.Definitions;
using Veyra.Core.Platforms.Windows;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Scenarios;

/// <summary>Service tickets for many service accounts, one after another, asked for with RC4 so they can be cracked offline.</summary>
internal sealed class KerberoastingActivity : Activity
{
    public override string Id => "adversary.credential-access.kerberoasting";

    public override CausalLabel Label => CausalLabel.Malicious;

    public override ImmutableArray<string> Parameters { get; } = ["account", "source", "services", "spacing"];

    public override ImmutableArray<string> Required { get; } = ["account", "source", "services"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldAccount account = context.Args.Account("account");
        WorldHost source = context.Args.Host("source");
        Distribution spacing = context.Args.Dist("spacing", Distribution.Uniform(0.2, 2));
        CausalContext cause = context.NewCause();
        SimInstant at = context.Start;
        SimInstant last = context.Start;
        string[] services = [.. context.Args.List("services").OfType<TextValue>().Select(v => v.Text)];
        foreach (string service in services)
        {
            context.Schedule(at, new ServiceTicketAction(account.SamAccountName, source.Id, service, "0x17"), cause);
            last = at;
            at += Seconds(Math.Max(0.05, spacing.Sample(context.Random)));
        }

        return Result(context, last, "success", ("tickets", Number(services.Length)), ("account", account.SamAccountName));
    }
}

/// <summary>The tickets a company asks for on an ordinary day: with AES, one now and then, by different people.</summary>
internal sealed class OrdinaryTicketsActivity : Activity
{
    public override string Id => "benign.kerberos.service-tickets";

    public override CausalLabel Label => CausalLabel.Benign;

    public override ImmutableArray<string> Parameters { get; } = ["services", "days", "perDay"];

    public override ImmutableArray<string> Required { get; } = ["services", "days"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        string[] services = [.. context.Args.List("services").OfType<TextValue>().Select(v => v.Text)];
        int days = context.Args.Int("days", 3);
        int perDay = context.Args.Int("perDay", 40);
        SimInstant last = context.Start;
        for (int day = 0; day < days; day++)
        {
            SimInstant at = context.Start + TimeSpan.FromDays(day);
            for (int i = 0; i < perDay && at < context.WindowEnd; i++)
            {
                string service = services[context.Random.NextInt32(0, services.Length)];
                context.Schedule(at, new ServiceTicketAction(null, null, service, "0x12"), context.NewCause());
                last = at;
                at += Seconds(context.Random.NextInt32(120, 1500));
            }
        }

        return Result(context, last, "success", ("days", Number(days)));
    }
}

/// <summary>An account is put into Domain Admins with the built-in command from a session.</summary>
internal sealed class DomainAdminActivity : Activity
{
    public override string Id => "adversary.persistence.domain-admin";

    public override CausalLabel Label => CausalLabel.Malicious;

    public override ImmutableArray<string> Parameters { get; } = ["target", "account", "member"];

    public override ImmutableArray<string> Required { get; } = ["target", "account", "member"];

    public override string ActorKind => "any";

    public override ImmutableArray<string> Produces { get; } = [SourceIdsText.WindowsSysmon, SourceIdsText.WindowsSecurity];

    public override StepResult Plan(ActivityContext context)
    {
        WorldHost target = context.Args.Host("target");
        WorldAccount account = context.Args.Account("account");
        WorldAccount member = context.Args.Account("member");
        string line = $"net group \"Domain Admins\" {member.SamAccountName} /domain /add";
        CausalContext cause = context.NewCause();
        context.Schedule(context.Start, new SessionCommandAction(target.Id, account.SamAccountName, SessionCommand.RunCommand, line, "net", null), cause);

        // Long enough for a shell to open first when the session has none yet.
        SimInstant added = context.Start + TimeSpan.FromSeconds(4);
        context.Schedule(added, new AddDomainAdminAction(target.Id, account.SamAccountName, member.SamAccountName), cause);
        return Result(context, added, "success", ("member", member.SamAccountName), ("commandLine", line));
    }
}
