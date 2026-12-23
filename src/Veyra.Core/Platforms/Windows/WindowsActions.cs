using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Platforms.Windows;

internal enum CredentialGuess
{
    Correct,
    Wrong,
}

internal sealed record InteractiveLogonAction(HostId Host, string Account, CredentialGuess Guess) : ActionRequest
{
    public override string Kind => "windows.logon.interactive";
}

internal sealed record RdpConnectAction(
    HostId Target,
    string Account,
    CredentialGuess Guess,
    string SourceAddress,
    string ClientWorkstation,
    bool ViaInternet,
    TimeSpan SessionLength,
    bool DisconnectOnly) : ActionRequest
{
    public override string Kind => "windows.rdp.connect";
}

internal sealed record DirectoryAuthAction(string Account, CredentialGuess Guess, string SourceAddress, string ClientWorkstation) : ActionRequest
{
    public override string Kind => "windows.credential.validate";
}

internal sealed record LogoffAction(HostId Host, ulong LogonId, bool UserInitiated, bool DisconnectFirst) : ActionRequest
{
    public override string Kind => "windows.logoff";
}

internal sealed record StartProcessAction(HostId Host, ulong LogonId, string ImageKey, string Arguments, string? ParentImageKey, TimeSpan? Lifetime) : ActionRequest
{
    public override string Kind => "windows.process.start";
}

internal sealed record ExitProcessAction(HostId Host, ulong LogonId, uint ProcessId) : ActionRequest
{
    public override string Kind => "windows.process.exit";
}

internal sealed record UnlockAccountAction(string Account, string ActorAccount) : ActionRequest
{
    public override string Kind => "ad.account.unlock";
}

internal sealed record RebootHostAction(HostId Host, TimeSpan Downtime) : ActionRequest
{
    public override string Kind => "windows.shutdown";
}

internal sealed record BootHostAction(HostId Host) : ActionRequest
{
    public override string Kind => "windows.boot";
}

/// <summary>Shared logic of authentication-related handlers.</summary>
internal static class AuthLogic
{
    public static LogonOutcome Evaluate(WindowsRuntime runtime, WorldAccount? account, CredentialGuess guess, SimInstant now, out bool newlyLocked)
    {
        newlyLocked = false;
        if (account is null)
        {
            return LogonOutcome.UnknownUser;
        }

        AccountState state = runtime.Account(account.SamAccountName);
        if (state.LockedUntil is { } until)
        {
            if (now < until)
            {
                return LogonOutcome.LockedOut;
            }

            state.LockedUntil = null;
            state.BadPasswordCount = 0;
        }

        if (guess == CredentialGuess.Correct)
        {
            state.BadPasswordCount = 0;
            return LogonOutcome.Success;
        }

        if (now - state.LastBadPassword > WindowsRuntime.LockoutObservationWindow)
        {
            state.BadPasswordCount = 0;
        }

        state.BadPasswordCount++;
        state.LastBadPassword = now;
        if (state.BadPasswordCount >= WindowsRuntime.LockoutThreshold)
        {
            state.LockedUntil = now + WindowsRuntime.LockoutDuration;
            newlyLocked = true;
        }

        return LogonOutcome.BadPassword;
    }

    public static int Ephemeral(WindowsRuntime runtime, ActionContext context) => context.Random.NextInt32(runtime.Platform.EphemeralPortMin, runtime.Platform.EphemeralPortMax);
}

/// <summary>Interactive console logon of a domain account at a workstation (Kerberos).</summary>
internal sealed class InteractiveLogonHandler : IActionHandler<InteractiveLogonAction>
{
    private readonly WindowsRuntime _runtime;

    public InteractiveLogonHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(InteractiveLogonAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldHost host = world.GetHost(request.Host);
        WorldHost dc = world.DomainController;
        WorldAccount? account = world.FindAccount(request.Account);
        HostRuntime hostRuntime = _runtime.Host(host.Id);
        LogonOutcome outcome = AuthLogic.Evaluate(_runtime, account, request.Guess, context.Now, out bool locked);
        ulong luid = outcome == LogonOutcome.Success ? hostRuntime.NextLogonId(context.Random) : 0;
        string guid = outcome == LogonOutcome.Success ? WindowsRuntime.NewGuid(context.Random) : "{00000000-0000-0000-0000-000000000000}";

        context.Emit(new AuthenticationAttempted(
            host.Id, dc.Id, request.Account, account?.Sid, account?.IsAdministrator ?? false, 2, "Kerberos", "User32 ",
            "-", 0, host.Name, outcome, luid, 0, guid, CountsAsNetworkLogon: false));

        if (locked && account is not null)
        {
            context.Emit(new AccountLockedOut(dc.Id, account.SamAccountName, account.Sid, host.Name), TimeSpan.FromMilliseconds(40));
        }

        if (outcome != LogonOutcome.Success || account is null)
        {
            return;
        }

        int terminalSession = hostRuntime.NextTerminalSession();
        LogonSession session = new(account, host.Id, luid, 2, terminalSession, guid, null, "console");
        hostRuntime.Sessions[luid] = session;
        ProcessLifecycle.StartShell(_runtime, context, session, "winlogon", TimeSpan.FromMilliseconds(120));
    }
}

/// <summary>Process creation, shell start-up and termination.</summary>
internal static class ProcessLifecycle
{
    public static ProcessRecord Create(WindowsRuntime runtime, ActionContext context, LogonSession session, ImageDefinition image, string commandLine, ProcessRecord? parent, string? parentImageOverride, TimeSpan delay)
    {
        WorldHost host = runtime.World.GetHost(session.Host);
        HostRuntime hostRuntime = runtime.Host(session.Host);
        uint pid = hostRuntime.NextProcessId(context.Random);
        string guid = hostRuntime.NewProcessGuid(context.Now + delay);
        string user = runtime.World.NetBiosDomain + "\\" + session.Account.SamAccountName;
        ProcessRecord process = new(pid, image, guid, commandLine, user, session.Account.Sid, session.LogonId, session.TerminalSessionId);
        session.Live.Add(process);

        uint parentPid = parent?.Id ?? hostRuntime.LsassProcessId + 28;
        string parentImage = parent?.Image.Path ?? runtime.Images.Get(parentImageOverride ?? "userinit").Path;
        string parentCommand = parent?.CommandLine ?? parentImage;
        string parentGuid = parent?.Guid ?? hostRuntime.NewProcessGuid(context.Now - TimeSpan.FromMinutes(1));
        string integrity = session.Account.IsAdministrator && session.LogonType != 3 ? "High" : "Medium";
        context.Emit(
            new ProcessStarted(
                session.Host, pid, image.Path, commandLine, "C:\\Windows\\system32\\", user, session.Account.Sid, session.LogonId, session.TerminalSessionId,
                integrity, parentPid, parentImage, parentCommand, parent?.UserName ?? "NT AUTHORITY\\SYSTEM", guid, parentGuid, session.LogonGuid,
                WindowsRuntime.InfoFor(image, host), session.Account.IsAdministrator ? "%%1937" : "%%1938"),
            delay);
        return process;
    }

    public static void StartShell(WindowsRuntime runtime, ActionContext context, LogonSession session, string parentKey, TimeSpan offset)
    {
        ProcessRecord userinit = Create(runtime, context, session, runtime.Images.Get("userinit"), "C:\\Windows\\system32\\userinit.exe", null, parentKey, offset);
        ProcessRecord explorer = Create(runtime, context, session, runtime.Images.Get("explorer"), "C:\\Windows\\Explorer.EXE", userinit, null, offset + TimeSpan.FromMilliseconds(180));
        session.Shell = explorer;
        session.Live.Remove(userinit);
        context.Emit(new ProcessExited(session.Host, userinit.Id, userinit.Image.Path, userinit.Guid, userinit.UserName, session.LogonId), offset + TimeSpan.FromMilliseconds(420));
    }

    public static void ExitAll(ActionContext context, LogonSession session, WindowsRuntime runtime)
    {
        _ = runtime;
        double offsetMs = 5;
        foreach (ProcessRecord process in session.Live)
        {
            offsetMs += context.Random.NextInt32(2, 40);
            context.Emit(new ProcessExited(session.Host, process.Id, process.Image.Path, process.Guid, process.UserName, session.LogonId), TimeSpan.FromMilliseconds(Math.Min(offsetMs, 1900)));
        }

        session.Live.Clear();
    }
}

/// <summary>Remote Desktop connection with Network Level Authentication.</summary>
internal sealed class RdpConnectHandler : IActionHandler<RdpConnectAction>
{
    private readonly WindowsRuntime _runtime;

    public RdpConnectHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(RdpConnectAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldHost target = world.GetHost(request.Target);
        WorldHost dc = world.DomainController;
        WorldAccount? account = world.FindAccount(request.Account);
        HostRuntime hostRuntime = _runtime.Host(target.Id);
        int sourcePort = AuthLogic.Ephemeral(_runtime, context);

        if (request.ViaInternet)
        {
            context.Emit(new FirewallDecision(
                "rdp-forward", Logged: true, "igb0", "pass", "in", "tcp", request.SourceAddress, sourcePort, target.IpAddress, 3389, 52, "S",
                context.Random.NextInt32(110, 120), context.Random.NextInt32(1, 65000), context.Random.NextInt64(1, uint.MaxValue), 64240));
        }

        var t = TimeSpan.FromMilliseconds(35);
        context.Emit(new RemoteSessionEvent(target.Id, RemoteSessionKind.ListenerReceivedConnection, world.NetBiosDomain, string.Empty, 0, request.SourceAddress), t);

        LogonOutcome outcome = AuthLogic.Evaluate(_runtime, account, request.Guess, context.Now + t, out bool locked);
        ulong networkLuid = outcome == LogonOutcome.Success ? hostRuntime.NextLogonId(context.Random) : 0;
        t += TimeSpan.FromMilliseconds(context.Random.NextInt32(40, 220));
        context.Emit(
            new AuthenticationAttempted(
                target.Id, dc.Id, request.Account, account?.Sid, account?.IsAdministrator ?? false, 3, "NTLM", "NtLmSsp ",
                request.SourceAddress, sourcePort, request.ClientWorkstation, outcome, networkLuid, 0, "{00000000-0000-0000-0000-000000000000}", CountsAsNetworkLogon: true),
            t);
        if (locked && account is not null)
        {
            context.Emit(new AccountLockedOut(dc.Id, account.SamAccountName, account.Sid, request.ClientWorkstation), t + TimeSpan.FromMilliseconds(30));
        }

        if (outcome != LogonOutcome.Success || account is null)
        {
            return;
        }

        context.Emit(new LogonSessionEnded(target.Id, account.SamAccountName, account.Sid, networkLuid, 3, UserInitiated: false), TimeSpan.FromMilliseconds(1900));
        context.Emit(new RemoteSessionEvent(target.Id, RemoteSessionKind.AuthenticationSucceeded, world.NetBiosDomain, account.SamAccountName, 0, request.SourceAddress), t + TimeSpan.FromMilliseconds(15));
        context.Schedule(TimeSpan.FromMilliseconds(2200), new RdpSessionStartAction(target.Id, account.SamAccountName, request.SourceAddress, request.ClientWorkstation, request.SessionLength, request.DisconnectOnly));
    }
}

internal sealed record RdpSessionStartAction(HostId Target, string Account, string SourceAddress, string ClientWorkstation, TimeSpan SessionLength, bool DisconnectOnly) : ActionRequest
{
    public override string Kind => "windows.rdp.session";
}

/// <summary>Establishes the remote-interactive session after NLA succeeded.</summary>
internal sealed class RdpSessionStartHandler : IActionHandler<RdpSessionStartAction>
{
    private readonly WindowsRuntime _runtime;

    public RdpSessionStartHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(RdpSessionStartAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldHost target = world.GetHost(request.Target);
        WorldAccount account = world.FindAccount(request.Account)!;
        HostRuntime hostRuntime = _runtime.Host(target.Id);
        ulong luid = hostRuntime.NextLogonId(context.Random);
        string guid = "{00000000-0000-0000-0000-000000000000}";
        int sessionId = hostRuntime.NextTerminalSession() + 1;
        context.Emit(new AuthenticationAttempted(
            target.Id, world.DomainController.Id, account.SamAccountName, account.Sid, account.IsAdministrator, 10, "Negotiate", "User32 ",
            request.SourceAddress, 0, request.ClientWorkstation, LogonOutcome.Success, luid, 0, guid, CountsAsNetworkLogon: false));
        LogonSession session = new(account, target.Id, luid, 10, sessionId, guid, null, request.SourceAddress);
        hostRuntime.Sessions[luid] = session;
        context.Emit(new RemoteSessionEvent(target.Id, RemoteSessionKind.SessionLogon, world.NetBiosDomain, account.SamAccountName, sessionId, request.SourceAddress), TimeSpan.FromMilliseconds(300));
        ProcessLifecycle.StartShell(_runtime, context, session, "winlogon", TimeSpan.FromMilliseconds(500));
        context.Emit(new RemoteSessionEvent(target.Id, RemoteSessionKind.ShellStart, world.NetBiosDomain, account.SamAccountName, sessionId, request.SourceAddress), TimeSpan.FromMilliseconds(1700));
        context.Schedule(request.SessionLength, new LogoffAction(target.Id, luid, UserInitiated: !request.DisconnectOnly, DisconnectFirst: request.DisconnectOnly));
    }
}

/// <summary>Session end: logoff or disconnect followed by reaping.</summary>
internal sealed class LogoffHandler : IActionHandler<LogoffAction>
{
    private readonly WindowsRuntime _runtime;

    public LogoffHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(LogoffAction request, ActionContext context)
    {
        HostRuntime hostRuntime = _runtime.Host(request.Host);
        if (!hostRuntime.Sessions.TryGetValue(request.LogonId, out LogonSession? session))
        {
            return;
        }

        WorldModel world = _runtime.World;
        bool remote = session.LogonType == 10;
        if (request.DisconnectFirst && remote)
        {
            context.Emit(new RemoteSessionEvent(request.Host, RemoteSessionKind.SessionDisconnected, world.NetBiosDomain, session.Account.SamAccountName, session.TerminalSessionId, session.Source));
            context.Schedule(
                TimeSpan.FromMinutes(context.Random.NextInt32(55, 130)),
                new LogoffAction(request.Host, request.LogonId, UserInitiated: false, DisconnectFirst: false));
            return;
        }

        hostRuntime.Sessions.Remove(request.LogonId);
        ProcessLifecycle.ExitAll(context, session, _runtime);
        if (remote)
        {
            context.Emit(new RemoteSessionEvent(request.Host, RemoteSessionKind.SessionLogoff, world.NetBiosDomain, session.Account.SamAccountName, session.TerminalSessionId, session.Source), TimeSpan.FromMilliseconds(1500));
        }

        context.Emit(new LogonSessionEnded(request.Host, session.Account.SamAccountName, session.Account.Sid, session.LogonId, session.LogonType, request.UserInitiated), TimeSpan.FromMilliseconds(1800));
    }
}

/// <summary>Starts a process inside an existing session.</summary>
internal sealed class StartProcessHandler : IActionHandler<StartProcessAction>
{
    private readonly WindowsRuntime _runtime;

    public StartProcessHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(StartProcessAction request, ActionContext context)
    {
        HostRuntime hostRuntime = _runtime.Host(request.Host);
        if (!hostRuntime.Sessions.TryGetValue(request.LogonId, out LogonSession? session))
        {
            return;
        }

        ProcessRecord? parent = session.Shell;
        if (request.ParentImageKey is { } parentKey)
        {
            parent = session.Live.FindLast(p => p.Image.Key == parentKey) ?? parent;
        }

        ImageDefinition image = _runtime.Images.Get(request.ImageKey);
        string commandLine = request.Arguments.Length == 0 ? "\"" + image.Path + "\"" : request.Arguments;
        ProcessRecord process = ProcessLifecycle.Create(_runtime, context, session, image, commandLine, parent, null, TimeSpan.Zero);
        if (request.Lifetime is { } life)
        {
            // The process stays in the session until its exit action runs, so children started meanwhile find it as their parent.
            context.Schedule(life, new ExitProcessAction(request.Host, session.LogonId, process.Id));
        }
    }
}

internal sealed class ExitProcessHandler : IActionHandler<ExitProcessAction>
{
    private readonly WindowsRuntime _runtime;

    public ExitProcessHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(ExitProcessAction request, ActionContext context)
    {
        HostRuntime hostRuntime = _runtime.Host(request.Host);
        if (!hostRuntime.Sessions.TryGetValue(request.LogonId, out LogonSession? session))
        {
            return;
        }

        ProcessRecord? process = session.Live.Find(p => p.Id == request.ProcessId);
        if (process is null)
        {
            return;
        }

        session.Live.Remove(process);
        context.Emit(new ProcessExited(request.Host, process.Id, process.Image.Path, process.Guid, process.UserName, session.LogonId));
    }
}

/// <summary>NTLM validation of a network credential at the domain controller (for example a phone on Wi-Fi).</summary>
internal sealed class DirectoryAuthHandler : IActionHandler<DirectoryAuthAction>
{
    private readonly WindowsRuntime _runtime;

    public DirectoryAuthHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(DirectoryAuthAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldHost dc = world.DomainController;
        WorldAccount? account = world.FindAccount(request.Account);
        LogonOutcome outcome = AuthLogic.Evaluate(_runtime, account, request.Guess, context.Now, out bool locked);
        ulong luid = outcome == LogonOutcome.Success ? _runtime.Host(dc.Id).NextLogonId(context.Random) : 0;
        context.Emit(new AuthenticationAttempted(
            dc.Id, dc.Id, request.Account, account?.Sid, account?.IsAdministrator ?? false, 3, "NTLM", "NtLmSsp ",
            request.SourceAddress, AuthLogic.Ephemeral(_runtime, context), request.ClientWorkstation, outcome, luid, 0, "{00000000-0000-0000-0000-000000000000}", CountsAsNetworkLogon: true));
        if (locked && account is not null)
        {
            context.Emit(new AccountLockedOut(dc.Id, account.SamAccountName, account.Sid, request.ClientWorkstation), TimeSpan.FromMilliseconds(60));
        }

        if (outcome == LogonOutcome.Success && account is not null)
        {
            context.Emit(new LogonSessionEnded(dc.Id, account.SamAccountName, account.Sid, luid, 3, UserInitiated: false), TimeSpan.FromMilliseconds(900));
        }
    }
}

/// <summary>An administrator unlocks an account, authenticating to the domain controller first.</summary>
internal sealed class UnlockAccountHandler : IActionHandler<UnlockAccountAction>
{
    private readonly WindowsRuntime _runtime;

    public UnlockAccountHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(UnlockAccountAction request, ActionContext context)
    {
        WorldModel world = _runtime.World;
        WorldHost dc = world.DomainController;
        WorldAccount? target = world.FindAccount(request.Account);
        WorldAccount? actor = world.FindAccount(request.ActorAccount);
        if (target is null || actor is null)
        {
            return;
        }

        WorldHost adminHost = world.GetHost(actor.Workstation ?? dc.Id);
        ulong luid = _runtime.Host(dc.Id).NextLogonId(context.Random);
        string guid = WindowsRuntime.NewGuid(context.Random);
        context.Emit(new AuthenticationAttempted(
            dc.Id, dc.Id, actor.SamAccountName, actor.Sid, true, 3, "Kerberos", "Kerberos",
            adminHost.IpAddress, AuthLogic.Ephemeral(_runtime, context), adminHost.Name, LogonOutcome.Success, luid, 0, guid, CountsAsNetworkLogon: false));
        AccountState state = _runtime.Account(target.SamAccountName);
        state.LockedUntil = null;
        state.BadPasswordCount = 0;
        context.Emit(new AccountUnlocked(dc.Id, target.SamAccountName, target.Sid, actor.SamAccountName, actor.Sid, luid), TimeSpan.FromMilliseconds(250));
        context.Emit(new LogonSessionEnded(dc.Id, actor.SamAccountName, actor.Sid, luid, 3, UserInitiated: false), TimeSpan.FromMilliseconds(1200));
    }
}

/// <summary>Host reboot: shutdown now, boot after the downtime.</summary>
internal sealed class RebootHostHandler : IActionHandler<RebootHostAction>
{
    private readonly WindowsRuntime _runtime;

    public RebootHostHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(RebootHostAction request, ActionContext context)
    {
        HostRuntime hostRuntime = _runtime.Host(request.Host);
        List<ulong> open = [.. hostRuntime.Sessions.Keys];
        foreach (ulong luid in open)
        {
            LogonSession session = hostRuntime.Sessions[luid];
            hostRuntime.Sessions.Remove(luid);
            session.Live.Clear();
        }

        context.Emit(new SystemEvent(request.Host, SystemEventKind.Shutdown, string.Empty, string.Empty), TimeSpan.FromMilliseconds(100));
        context.Schedule(request.Downtime, new BootHostAction(request.Host));
    }
}

internal sealed class BootHostHandler : IActionHandler<BootHostAction>
{
    public void Handle(BootHostAction request, ActionContext context)
    {
        context.Emit(new SystemEvent(request.Host, SystemEventKind.Boot, string.Empty, string.Empty));
    }
}

internal static class ImmutableHelpers
{
    public static ImmutableArray<T> Of<T>(params T[] values) => [.. values];

    public static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

internal enum SessionCommand
{
    Browse,
    Launch,
    RunCommand,
    EndShift,
}

/// <summary>A command in an existing session of an account: launching apps, browsing, shell commands and ending the shift.</summary>
internal sealed record SessionCommandAction(HostId Host, string Account, SessionCommand Command, string Argument, string ImageKey, TimeSpan? Lifetime) : ActionRequest
{
    public override string Kind => "windows.session.command";
}

/// <summary>A background service lookup by the host's own svchost (time sync, update checks).</summary>
internal sealed record BackgroundDnsAction(HostId Host, string Name) : ActionRequest
{
    public override string Kind => "windows.service.dns";
}

/// <summary>The service control manager registers a service that someone in a session asked for.</summary>
internal sealed record InstallServiceAction(HostId Host, string Account, string ServiceName, string ImagePath) : ActionRequest
{
    public override string Kind => "windows.service.install";
}

internal sealed class InstallServiceHandler : IActionHandler<InstallServiceAction>
{
    private readonly WindowsRuntime _runtime;

    public InstallServiceHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(InstallServiceAction request, ActionContext context)
    {
        // Nobody signed in, nobody to have asked.
        if (_runtime.Host(request.Host).Sessions.Values.Any(s => string.Equals(s.Account.SamAccountName, request.Account, StringComparison.OrdinalIgnoreCase) && s.LogonType is 2 or 10))
        {
            context.Emit(new SystemEvent(request.Host, SystemEventKind.ServiceInstalled, request.ServiceName, request.ImagePath));
        }
    }
}

/// <summary>Someone in a session creates a local account, or (when <c>Grouped</c>) makes it an administrator.</summary>
internal sealed record CreateLocalAdministratorAction(HostId Host, string Account, string NewName, string Sid, bool Grouped) : ActionRequest
{
    public override string Kind => "windows.account.create";
}

internal sealed class CreateLocalAdministratorHandler : IActionHandler<CreateLocalAdministratorAction>
{
    private readonly WindowsRuntime _runtime;

    public CreateLocalAdministratorHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(CreateLocalAdministratorAction request, ActionContext context)
    {
        // Nobody signed in, nobody to have asked.
        LogonSession? session = _runtime.Host(request.Host).Sessions.Values
            .Where(s => string.Equals(s.Account.SamAccountName, request.Account, StringComparison.OrdinalIgnoreCase) && s.LogonType is 2 or 10)
            .OrderBy(s => s.LogonId)
            .FirstOrDefault();
        if (session is not null)
        {
            context.Emit(new LocalAdministratorCreated(request.Host, request.NewName, request.Sid, session.Account.SamAccountName, session.Account.Sid, session.LogonId, request.Grouped));
        }
    }
}

/// <summary>Someone in a session empties the Security log.</summary>
internal sealed record ClearSecurityLogAction(HostId Host, string Account) : ActionRequest
{
    public override string Kind => "windows.log.clear";
}

internal sealed class ClearSecurityLogHandler : IActionHandler<ClearSecurityLogAction>
{
    private readonly WindowsRuntime _runtime;

    public ClearSecurityLogHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(ClearSecurityLogAction request, ActionContext context)
    {
        LogonSession? session = _runtime.Host(request.Host).Sessions.Values
            .Where(s => string.Equals(s.Account.SamAccountName, request.Account, StringComparison.OrdinalIgnoreCase) && s.LogonType is 2 or 10)
            .OrderBy(s => s.LogonId)
            .FirstOrDefault();
        if (session is not null)
        {
            context.Emit(new SecurityLogCleared(request.Host, session.Account.SamAccountName, session.Account.Sid, session.LogonId));
        }
    }
}

internal sealed class SessionCommandHandler : IActionHandler<SessionCommandAction>
{
    private readonly WindowsRuntime _runtime;

    public SessionCommandHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(SessionCommandAction request, ActionContext context)
    {
        HostRuntime hostRuntime = _runtime.Host(request.Host);
        LogonSession? session = null;
        foreach (LogonSession candidate in hostRuntime.Sessions.Values)
        {
            if (string.Equals(candidate.Account.SamAccountName, request.Account, StringComparison.OrdinalIgnoreCase) && candidate.LogonType is 2 or 10)
            {
                session = candidate;
            }
        }

        if (session is null)
        {
            return;
        }

        switch (request.Command)
        {
            case SessionCommand.EndShift:
                context.Schedule(TimeSpan.Zero, new LogoffAction(request.Host, session.LogonId, UserInitiated: true, DisconnectFirst: false));
                break;
            case SessionCommand.Launch:
                context.Schedule(TimeSpan.Zero, new StartProcessAction(request.Host, session.LogonId, request.ImageKey, string.Empty, null, request.Lifetime));
                break;
            case SessionCommand.Browse:
                {
                    ProcessRecord? browser = session.Live.Find(p => p.Image.Key == "chrome");
                    if (browser is null)
                    {
                        context.Schedule(TimeSpan.Zero, new StartProcessAction(request.Host, session.LogonId, "chrome", string.Empty, null, null));
                        context.Schedule(TimeSpan.FromSeconds(1.5), request with { });
                        return;
                    }

                    context.Schedule(
                        TimeSpan.Zero,
                        new Network.DnsLookupAction(request.Host, browser.Id, browser.Image.Path, browser.Guid, browser.UserName, request.Argument));
                    break;
                }

            case SessionCommand.RunCommand:
                {
                    ProcessRecord? shell = session.Live.Find(p => p.Image.Key == "cmd");
                    if (shell is null)
                    {
                        context.Schedule(TimeSpan.Zero, new StartProcessAction(request.Host, session.LogonId, "cmd", string.Empty, null, null));
                        context.Schedule(TimeSpan.FromSeconds(1.2), request);
                        return;
                    }

                    string line = request.Argument;
                    context.Schedule(TimeSpan.Zero, new StartProcessAction(request.Host, session.LogonId, request.ImageKey, line, "cmd", request.Lifetime ?? TimeSpan.FromMilliseconds(300)));
                    if (request.ImageKey == "net")
                    {
                        context.Schedule(TimeSpan.FromMilliseconds(30), new StartProcessAction(request.Host, session.LogonId, "net1", line.Replace("net ", "net1 ", StringComparison.Ordinal), "net", request.Lifetime ?? TimeSpan.FromMilliseconds(280)));
                    }

                    break;
                }
        }
    }
}

internal sealed class BackgroundDnsHandler : IActionHandler<BackgroundDnsAction>
{
    private readonly WindowsRuntime _runtime;

    public BackgroundDnsHandler(WindowsRuntime runtime) => _runtime = runtime;

    public void Handle(BackgroundDnsAction request, ActionContext context)
    {
        HostRuntime hostRuntime = _runtime.Host(request.Host);
        ProcessRecord svchost = hostRuntime.SystemProcess(_runtime.Images, "svchost", context.Now, context.Random, "NT AUTHORITY\\NETWORK SERVICE");
        context.Schedule(TimeSpan.Zero, new Network.DnsLookupAction(request.Host, svchost.Id, svchost.Image.Path, svchost.Guid, svchost.UserName, request.Name));
    }
}
