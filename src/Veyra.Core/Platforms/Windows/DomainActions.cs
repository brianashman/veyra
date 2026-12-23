using System;
using System.Linq;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Platforms.Windows;

/// <summary>
/// A request for a service ticket at the domain controller. Without an account, someone in the company asks from their
/// own workstation, as happens all day.
/// </summary>
internal sealed record ServiceTicketAction(string? Account, HostId? Source, string Service, string EncryptionType) : ActionRequest
{
    public override string Kind => "windows.kerberos.service-ticket";
}

internal sealed class ServiceTicketHandler : IActionHandler<ServiceTicketAction>
{
    private readonly WindowsRuntime _runtime;

    public ServiceTicketHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(ServiceTicketAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldAccount? account = request.Account is null
            ? world.Accounts[context.Random.NextInt32(0, world.Accounts.Length)]
            : world.FindAccount(request.Account);
        HostId? source = request.Source ?? account?.Workstation;
        if (account is null || source is null)
        {
            return;
        }

        // A service account's identifier only has to be the same every time the same name is asked for.
        int rid = 2000 + request.Service.Aggregate(0, (sum, c) => ((sum * 31) + c) % 7000);
        context.Emit(new ServiceTicketRequested(
            world.DomainController.Id,
            account.SamAccountName,
            request.Service,
            ImmutableHelpers.Invariant($"{world.DomainSid}-{rid}"),
            world.GetHost(source.Value).IpAddress,
            AuthLogic.Ephemeral(_runtime, context),
            request.EncryptionType,
            WindowsRuntime.NewGuid(context.Random)));
    }
}

/// <summary>Someone in a session adds an account to Domain Admins; the domain controller makes the change.</summary>
internal sealed record AddDomainAdminAction(HostId Host, string Account, string Member) : ActionRequest
{
    public override string Kind => "ad.group.add";
}

internal sealed class AddDomainAdminHandler : IActionHandler<AddDomainAdminAction>
{
    private readonly WindowsRuntime _runtime;

    public AddDomainAdminHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(AddDomainAdminAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldHost dc = world.DomainController;
        WorldAccount? member = world.FindAccount(request.Member);
        LogonSession? session = _runtime.Host(request.Host).Sessions.Values
            .Where(s => string.Equals(s.Account.SamAccountName, request.Account, StringComparison.OrdinalIgnoreCase) && s.LogonType is 2 or 10)
            .OrderBy(s => s.LogonId)
            .FirstOrDefault();
        if (session is null || member is null)
        {
            return;
        }

        WorldAccount actor = session.Account;
        ulong luid = _runtime.Host(dc.Id).NextLogonId(context.Random);
        context.Emit(new AuthenticationAttempted(
            dc.Id, dc.Id, actor.SamAccountName, actor.Sid, true, 3, "Kerberos", "Kerberos",
            world.GetHost(request.Host).IpAddress, AuthLogic.Ephemeral(_runtime, context), world.GetHost(request.Host).Name,
            LogonOutcome.Success, luid, 0, WindowsRuntime.NewGuid(context.Random), CountsAsNetworkLogon: false));
        string path = "DC=" + world.DnsDomain.Replace(".", ",DC=", StringComparison.Ordinal);
        context.Emit(
            new DomainAdminAdded(dc.Id, "CN=" + member.DisplayName + ",CN=Users," + path, member.Sid, actor.SamAccountName, actor.Sid, luid),
            TimeSpan.FromMilliseconds(250));
        context.Emit(new LogonSessionEnded(dc.Id, actor.SamAccountName, actor.Sid, luid, 3, UserInitiated: false), TimeSpan.FromMilliseconds(1200));
    }
}
