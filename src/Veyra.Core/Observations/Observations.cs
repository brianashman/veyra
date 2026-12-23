using System.Collections.Immutable;
using Veyra.Core.Primitives;

namespace Veyra.Core.Observations;

/// <summary>
/// Something that happened in the simulated world. Every observation carries all facts any sensor
/// might need, so sensors never re-derive facts from the world.
/// </summary>
internal abstract record Observation
{
    /// <summary>Gets the hosts whose local sensors may record this observation.</summary>
    public abstract ImmutableArray<HostId> LocalHosts { get; }

    /// <summary>Gets a value indicating whether network sensors on the path (firewall, DNS monitor) may see it.</summary>
    public virtual bool NetworkVisible => false;
}

internal enum LogonOutcome
{
    Success,
    BadPassword,
    UnknownUser,
    LockedOut,
    Disabled,
}

/// <summary>An authentication attempt against a host, validated by the domain controller.</summary>
internal sealed record AuthenticationAttempted(
    HostId TargetHost,
    HostId DomainController,
    string AccountName,
    string? AccountSid,
    bool IsPrivileged,
    int LogonType,
    string AuthenticationPackage,
    string LogonProcess,
    string SourceAddress,
    int SourcePort,
    string ClientWorkstation,
    LogonOutcome Outcome,
    ulong LogonId,
    ulong LinkedLogonId,
    string LogonGuid,
    bool CountsAsNetworkLogon) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [TargetHost, DomainController];
}

/// <summary>A logon session ended.</summary>
internal sealed record LogonSessionEnded(
    HostId Host,
    string AccountName,
    string AccountSid,
    ulong LogonId,
    int LogonType,
    bool UserInitiated) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}

/// <summary>An account was locked out by the domain controller.</summary>
internal sealed record AccountLockedOut(
    HostId DomainController,
    string AccountName,
    string AccountSid,
    string CallerComputer) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [DomainController];
}

/// <summary>A local account was created on a host and put into its Administrators group.</summary>
internal sealed record LocalAdministratorCreated(
    HostId Host,
    string AccountName,
    string AccountSid,
    string ActorName,
    string ActorSid,
    ulong ActorLogonId,
    bool Grouped) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}

/// <summary>The domain controller issued a ticket for a service.</summary>
internal sealed record ServiceTicketRequested(
    HostId DomainController,
    string AccountName,
    string ServiceName,
    string ServiceSid,
    string SourceAddress,
    int SourcePort,
    string EncryptionType,
    string LogonGuid) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [DomainController];
}

/// <summary>An account was added to Domain Admins.</summary>
internal sealed record DomainAdminAdded(
    HostId DomainController,
    string MemberName,
    string MemberSid,
    string ActorName,
    string ActorSid,
    ulong ActorLogonId) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [DomainController];
}

/// <summary>Someone emptied the Security log of a host.</summary>
internal sealed record SecurityLogCleared(HostId Host, string ActorName, string ActorSid, ulong ActorLogonId) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}

/// <summary>An administrator unlocked an account.</summary>
internal sealed record AccountUnlocked(
    HostId DomainController,
    string AccountName,
    string AccountSid,
    string ActorName,
    string ActorSid,
    ulong ActorLogonId) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [DomainController];
}

internal enum RemoteSessionKind
{
    ListenerReceivedConnection,
    AuthenticationSucceeded,
    SessionLogon,
    ShellStart,
    SessionLogoff,
    SessionDisconnected,
}

/// <summary>A Remote Desktop Services session event.</summary>
internal sealed record RemoteSessionEvent(
    HostId Host,
    RemoteSessionKind Kind,
    string DomainName,
    string UserName,
    int SessionId,
    string Address) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}

/// <summary>A process started on a host.</summary>
internal sealed record ProcessStarted(
    HostId Host,
    uint ProcessId,
    string Image,
    string CommandLine,
    string CurrentDirectory,
    string UserName,
    string UserSid,
    ulong LogonId,
    int SessionId,
    string IntegrityLevel,
    uint ParentProcessId,
    string ParentImage,
    string ParentCommandLine,
    string ParentUserName,
    string ProcessGuid,
    string ParentProcessGuid,
    string LogonGuid,
    ProcessImageInfo ImageInfo,
    string ElevationType) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}

/// <summary>A process ended on a host.</summary>
internal sealed record ProcessExited(
    HostId Host,
    uint ProcessId,
    string Image,
    string ProcessGuid,
    string UserName,
    ulong LogonId) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}

/// <summary>Version-resource facts and hashing identity of an executable image.</summary>
internal sealed record ProcessImageInfo(
    string FileVersion,
    string Description,
    string Product,
    string Company,
    string OriginalFileName,
    string Sha256);

/// <summary>A DNS query was resolved by the domain controller's DNS service.</summary>
internal sealed record DnsQueryResolved(
    HostId? ClientHost,
    uint ClientProcessId,
    string ClientImage,
    string ClientProcessGuid,
    string ClientUser,
    string ClientAddress,
    int ClientPort,
    string ServerAddress,
    string QueryName,
    int QueryType,
    string QueryTypeName,
    int ResponseCode,
    string ResponseCodeName,
    ImmutableArray<string> Answers,
    ImmutableArray<int> TtlSeconds,
    int TransactionId,
    string ConnectionUid,
    int RttMicroseconds) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => ClientHost is { } h ? [h] : [];

    public override bool NetworkVisible => true;
}

/// <summary>A firewall made a decision about a packet or flow start.</summary>
internal sealed record FirewallDecision(
    string RuleLabel,
    bool Logged,
    string Interface,
    string Action,
    string Direction,
    string Protocol,
    string SourceAddress,
    int SourcePort,
    string DestinationAddress,
    int DestinationPort,
    int PacketLength,
    string? TcpFlags,
    int Ttl,
    int IpId,
    long Sequence,
    int Window) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [];

    public override bool NetworkVisible => true;
}

/// <summary>Kinds of System-channel events Phase 1 models.</summary>
internal enum SystemEventKind
{
    Boot,
    Shutdown,
    TimeChanged,
    ServiceInstalled,
}

/// <summary>A host-level system event.</summary>
internal sealed record SystemEvent(
    HostId Host,
    SystemEventKind Kind,
    string Detail1,
    string Detail2) : Observation
{
    public override ImmutableArray<HostId> LocalHosts => [Host];
}
