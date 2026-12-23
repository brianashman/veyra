using System;
using System.Globalization;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.Time;
using Veyra.Core.World;

namespace Veyra.Core.Telemetry.Windows;

/// <summary>Renders observations into the Windows <c>Security</c> channel, driven by the host's audit policy.</summary>
internal sealed class WindowsSecuritySensor : WindowsChannelSensor, ISensor
{
    private const ulong AuditSuccess = 0x8020000000000000UL;
    private const ulong AuditFailure = 0x8010000000000000UL;
    private const string PrivilegeList = "SeSecurityPrivilege\r\n\t\t\tSeBackupPrivilege\r\n\t\t\tSeRestorePrivilege\r\n\t\t\tSeTakeOwnershipPrivilege\r\n\t\t\tSeDebugPrivilege\r\n\t\t\tSeSystemEnvironmentPrivilege\r\n\t\t\tSeLoadDriverPrivilege\r\n\t\t\tSeImpersonatePrivilege\r\n\t\t\tSeDelegateSessionUserImpersonatePrivilege";

    private readonly WorldHost _host;
    private readonly WorldModel _world;
    private readonly WindowsAuditPolicy _policy;
    private readonly HostId _hostId;

    public WindowsSecuritySensor(WorldHost host, WorldModel world, HostClock clock, SinkId sink, WindowsAuditPolicy policy, uint lsassProcessId)
        : base(host.Fqdn, clock, sink, lsassProcessId)
    {
        _host = host;
        _world = world;
        _policy = policy;
        _hostId = host.Id;
    }

    public void Render(in ObservationEnvelope observation, SensorContext context)
    {
        switch (observation.Payload)
        {
            case AuthenticationAttempted a:
                RenderAuthentication(observation, a, context);
                break;
            case LogonSessionEnded ended when ended.Host == _hostId:
                RenderLogoff(observation, ended, context);
                break;
            case AccountLockedOut locked when locked.DomainController == _hostId && _policy.AccountManagement:
                Emit(observation, context, 4740, 0, 13824, AuditSuccess, Fields(
                    "TargetUserName", locked.AccountName,
                    "TargetDomainName", locked.CallerComputer,
                    "TargetSid", locked.AccountSid,
                    "SubjectUserSid", "S-1-5-18",
                    "SubjectUserName", _host.Name + "$",
                    "SubjectDomainName", _world.NetBiosDomain,
                    "SubjectLogonId", "0x3e7"));
                break;
            // 4720: the account exists.
            case LocalAdministratorCreated { Grouped: false } made when made.Host == _hostId && _policy.AccountManagement:
                Emit(observation, context, 4720, 0, 13824, AuditSuccess, Fields(
                    "TargetUserName", made.AccountName,
                    "TargetDomainName", _host.Name,
                    "TargetSid", made.AccountSid,
                    "SubjectUserSid", made.ActorSid,
                    "SubjectUserName", made.ActorName,
                    "SubjectDomainName", _world.NetBiosDomain,
                    "SubjectLogonId", Hex.Lower(made.ActorLogonId),
                    "SamAccountName", made.AccountName));
                break;
            // 4732: it was added to a local group, here Administrators.
            case LocalAdministratorCreated { Grouped: true } made when made.Host == _hostId && _policy.AccountManagement:
                Emit(observation, context, 4732, 0, 13826, AuditSuccess, Fields(
                    "MemberName", "-",
                    "MemberSid", made.AccountSid,
                    "TargetUserName", "Administrators",
                    "TargetDomainName", "Builtin",
                    "TargetSid", "S-1-5-32-544",
                    "SubjectUserSid", made.ActorSid,
                    "SubjectUserName", made.ActorName,
                    "SubjectDomainName", _world.NetBiosDomain,
                    "SubjectLogonId", Hex.Lower(made.ActorLogonId)));
                break;
            // Field names as Microsoft documents event 4769 (version 0); 0x17 is RC4-HMAC, 0x12 is AES256.
            // learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-4769
            case ServiceTicketRequested ticket when ticket.DomainController == _hostId && _policy.KerberosAuthentication:
                Emit(observation, context, 4769, 0, 14337, AuditSuccess, Fields(
                    "TargetUserName", ticket.AccountName + "@" + _world.DnsDomain.ToUpperInvariant(),
                    "TargetDomainName", _world.DnsDomain.ToUpperInvariant(),
                    "ServiceName", ticket.ServiceName,
                    "ServiceSid", ticket.ServiceSid,
                    "TicketOptions", "0x40810000",
                    "TicketEncryptionType", ticket.EncryptionType,
                    "IpAddress", "::ffff:" + ticket.SourceAddress,
                    "IpPort", ticket.SourcePort.ToString(CultureInfo.InvariantCulture),
                    "Status", "0x0",
                    "LogonGuid", ticket.LogonGuid,
                    "TransmittedServices", "-"));
                break;
            // 4728: added to a security-enabled global group. Microsoft documents its fields with 4732's; Domain Admins is RID 512.
            // learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-10/security/threat-protection/auditing/event-4732
            case DomainAdminAdded added when added.DomainController == _hostId && _policy.AccountManagement:
                Emit(observation, context, 4728, 0, 13826, AuditSuccess, Fields(
                    "MemberName", added.MemberName,
                    "MemberSid", added.MemberSid,
                    "TargetUserName", "Domain Admins",
                    "TargetDomainName", _world.NetBiosDomain,
                    "TargetSid", _world.DomainSid + "-512",
                    "SubjectUserSid", added.ActorSid,
                    "SubjectUserName", added.ActorName,
                    "SubjectDomainName", _world.NetBiosDomain,
                    "SubjectLogonId", Hex.Lower(added.ActorLogonId),
                    "PrivilegeList", "-"));
                break;
            // 1102 is written whatever the audit policy says, by the event log service itself.
            case SecurityLogCleared cleared when cleared.Host == _hostId:
                LogCleared(observation, context, cleared);
                break;
            case AccountUnlocked unlocked when unlocked.DomainController == _hostId && _policy.AccountManagement:
                Emit(observation, context, 4767, 0, 13824, AuditSuccess, Fields(
                    "TargetUserName", unlocked.AccountName,
                    "TargetDomainName", _world.NetBiosDomain,
                    "TargetSid", unlocked.AccountSid,
                    "SubjectUserSid", unlocked.ActorSid,
                    "SubjectUserName", unlocked.ActorName,
                    "SubjectDomainName", _world.NetBiosDomain,
                    "SubjectLogonId", Hex.Lower(unlocked.ActorLogonId)));
                break;
            case ProcessStarted started when started.Host == _hostId && _policy.ProcessCreation:
                RenderProcessCreation(observation, started, context);
                break;
            case SystemEvent system when system.Host == _hostId && system.Kind == SystemEventKind.Boot:
                Emit(observation, context, 4608, 0, 12288, AuditSuccess, Fields());
                break;
        }
    }

    private void RenderAuthentication(in ObservationEnvelope observation, AuthenticationAttempted a, SensorContext context)
    {
        if (a.TargetHost == _hostId)
        {
            if (a.Outcome == LogonOutcome.Success)
            {
                if (_policy.LogonSuccess)
                {
                    TimeSpan logonLatency = Emit(observation, context, 4624, 2, 12544, AuditSuccess, SuccessFields(a), activityId: ActivityGuid(a));
                    if (a.IsPrivileged && _policy.SpecialLogon)
                    {
                        Emit(observation, context, 4672, 0, 12548, AuditSuccess, Fields(
                            "SubjectUserSid", a.AccountSid ?? "S-1-0-0",
                            "SubjectUserName", a.AccountName,
                            "SubjectDomainName", _world.NetBiosDomain,
                            "SubjectLogonId", Hex.Lower(a.LogonId),
                            "PrivilegeList", PrivilegeList), activityId: ActivityGuid(a), notBefore: logonLatency);
                    }
                }
            }
            else if (_policy.LogonFailure)
            {
                Emit(observation, context, 4625, 0, 12546, AuditFailure, FailureFields(a));
            }
        }

        if (a.DomainController == _hostId && a.CountsAsNetworkLogon && _policy.CredentialValidation && a.AccountName != string.Empty)
        {
            string status = a.Outcome switch
            {
                LogonOutcome.Success => "0x0",
                LogonOutcome.BadPassword => "0xc000006a",
                LogonOutcome.UnknownUser => "0xc0000064",
                LogonOutcome.LockedOut => "0xc0000234",
                _ => "0xc0000072",
            };
            Emit(observation, context, 4776, 0, 14336, a.Outcome == LogonOutcome.Success ? AuditSuccess : AuditFailure, Fields(
                "PackageName", "MICROSOFT_AUTHENTICATION_PACKAGE_V1_0",
                "TargetUserName", a.AccountName,
                "Workstation", a.ClientWorkstation,
                "Status", status));
        }
        else if (a.DomainController == _hostId && !a.CountsAsNetworkLogon && a.AuthenticationPackage == "Kerberos" && _policy.KerberosAuthentication && a.AccountSid is not null)
        {
            string ip = "::ffff:" + (a.SourceAddress == "-" ? _world.GetHost(a.TargetHost).IpAddress : a.SourceAddress);
            if (a.Outcome == LogonOutcome.Success)
            {
                Emit(observation, context, 4768, 0, 14339, AuditSuccess, Fields(
                    "TargetUserName", a.AccountName,
                    "TargetDomainName", _world.NetBiosDomain,
                    "TargetSid", a.AccountSid,
                    "ServiceName", "krbtgt",
                    "ServiceSid", _world.DomainSid + "-502",
                    "TicketOptions", "0x40810010",
                    "Status", "0x0",
                    "TicketEncryptionType", "0x12",
                    "PreAuthType", "15",
                    "IpAddress", ip,
                    "IpPort", a.SourcePort.ToString(CultureInfo.InvariantCulture),
                    "CertIssuerName", string.Empty,
                    "CertSerialNumber", string.Empty,
                    "CertThumbprint", string.Empty));
            }
            else
            {
                Emit(observation, context, 4771, 0, 14339, AuditFailure, Fields(
                    "TargetUserName", a.AccountName,
                    "TargetSid", a.AccountSid,
                    "ServiceName", "krbtgt/" + _world.NetBiosDomain,
                    "TicketOptions", "0x40810010",
                    "Status", "0x18",
                    "PreAuthType", "2",
                    "IpAddress", ip,
                    "IpPort", a.SourcePort.ToString(CultureInfo.InvariantCulture),
                    "CertIssuerName", string.Empty,
                    "CertSerialNumber", string.Empty,
                    "CertThumbprint", string.Empty));
            }
        }
    }

    private System.Collections.Immutable.ImmutableArray<System.Collections.Generic.KeyValuePair<string, string>> SuccessFields(AuthenticationAttempted a)
    {
        bool network = a.LogonType == 3;
        bool remote = a.LogonType == 10;
        string subjectSid = network ? "S-1-0-0" : "S-1-5-18";
        string subjectName = network ? "-" : _host.Name + "$";
        string subjectDomain = network ? "-" : _world.NetBiosDomain;
        string subjectLogon = network ? "0x0" : "0x3e7";
        string ntlm = a.AuthenticationPackage == "NTLM" ? "NTLM V2" : "-";
        string keyLength = a.AuthenticationPackage == "NTLM" ? "128" : "0";
        string processName = network ? "-" : a.LogonType == 2 ? "C:\\Windows\\System32\\winlogon.exe" : "C:\\Windows\\System32\\svchost.exe";
        string processId = network ? "0x0" : a.LogonType == 2 ? "0x2a4" : "0x3d8";
        string ip = a.LogonType == 2 ? "-" : a.SourceAddress;
        string port = a.LogonType == 2 ? "-" : a.SourcePort.ToString(CultureInfo.InvariantCulture);
        return Fields(
            "SubjectUserSid", subjectSid,
            "SubjectUserName", subjectName,
            "SubjectDomainName", subjectDomain,
            "SubjectLogonId", subjectLogon,
            "TargetUserSid", a.AccountSid ?? "S-1-0-0",
            "TargetUserName", a.AccountName,
            "TargetDomainName", _world.NetBiosDomain,
            "TargetLogonId", Hex.Lower(a.LogonId),
            "LogonType", a.LogonType.ToString(CultureInfo.InvariantCulture),
            "LogonProcessName", a.LogonProcess,
            "AuthenticationPackageName", a.AuthenticationPackage,
            "WorkstationName", network ? a.ClientWorkstation : remote ? a.ClientWorkstation : _host.Name,
            "LogonGuid", a.LogonGuid,
            "TransmittedServices", "-",
            "LmPackageName", ntlm,
            "KeyLength", keyLength,
            "ProcessId", processId,
            "ProcessName", processName,
            "IpAddress", ip,
            "IpPort", port,
            "ImpersonationLevel", "%%1833",
            "RestrictedAdminMode", "-",
            "TargetOutboundUserName", "-",
            "TargetOutboundDomainName", "-",
            "VirtualAccount", "%%1843",
            "TargetLinkedLogonId", "0x0",
            "ElevatedToken", a.IsPrivileged && a.LogonType != 3 ? "%%1842" : "%%1843");
    }

    private System.Collections.Immutable.ImmutableArray<System.Collections.Generic.KeyValuePair<string, string>> FailureFields(AuthenticationAttempted a)
    {
        (string status, string sub, string reason) = a.Outcome switch
        {
            LogonOutcome.UnknownUser => ("0xc000006d", "0xc0000064", "%%2313"),
            LogonOutcome.LockedOut => ("0xc0000234", "0x0", "%%2307"),
            LogonOutcome.Disabled => ("0xc000006e", "0xc0000072", "%%2310"),
            _ => ("0xc000006d", "0xc000006a", "%%2313"),
        };

        bool interactive = a.LogonType == 2;
        return Fields(
            "SubjectUserSid", interactive ? "S-1-5-18" : "S-1-0-0",
            "SubjectUserName", interactive ? _host.Name + "$" : "-",
            "SubjectDomainName", interactive ? _world.NetBiosDomain : "-",
            "SubjectLogonId", interactive ? "0x3e7" : "0x0",
            "TargetUserSid", "S-1-0-0",
            "TargetUserName", a.AccountName,
            "TargetDomainName", _world.NetBiosDomain,
            "Status", status,
            "FailureReason", reason,
            "SubStatus", sub,
            "LogonType", a.LogonType.ToString(CultureInfo.InvariantCulture),
            "LogonProcessName", a.LogonProcess,
            "AuthenticationPackageName", a.AuthenticationPackage,
            "WorkstationName", a.ClientWorkstation,
            "TransmittedServices", "-",
            "LmPackageName", "-",
            "KeyLength", "0",
            "ProcessId", interactive ? "0x2a4" : "0x0",
            "ProcessName", interactive ? "C:\\Windows\\System32\\winlogon.exe" : "-",
            "IpAddress", interactive ? "127.0.0.1" : a.SourceAddress,
            "IpPort", interactive ? "0" : a.SourcePort.ToString(CultureInfo.InvariantCulture));
    }

    private void RenderLogoff(in ObservationEnvelope observation, LogonSessionEnded ended, SensorContext context)
    {
        if (!_policy.Logoff)
        {
            return;
        }

        TimeSpan? userLogoffLatency = null;
        if (ended.UserInitiated && (ended.LogonType == 2 || ended.LogonType == 10))
        {
            userLogoffLatency = Emit(observation, context, 4647, 0, 12545, AuditSuccess, Fields(
                "TargetUserSid", ended.AccountSid,
                "TargetUserName", ended.AccountName,
                "TargetDomainName", _world.NetBiosDomain,
                "TargetLogonId", Hex.Lower(ended.LogonId)));
        }

        Emit(observation, context, 4634, 0, 12545, AuditSuccess, Fields(
            "TargetUserSid", ended.AccountSid,
            "TargetUserName", ended.AccountName,
            "TargetDomainName", _world.NetBiosDomain,
            "TargetLogonId", Hex.Lower(ended.LogonId),
            "LogonType", ended.LogonType.ToString(CultureInfo.InvariantCulture)), notBefore: userLogoffLatency);
    }

    private void RenderProcessCreation(in ObservationEnvelope observation, ProcessStarted p, SensorContext context)
    {
        Emit(observation, context, 4688, 2, 13312, AuditSuccess, Fields(
            "SubjectUserSid", p.UserSid,
            "SubjectUserName", p.UserName,
            "SubjectDomainName", _world.NetBiosDomain,
            "SubjectLogonId", Hex.Lower(p.LogonId),
            "NewProcessId", Hex.Lower(p.ProcessId),
            "NewProcessName", p.Image,
            "TokenElevationType", p.ElevationType,
            "ProcessId", Hex.Lower(p.ParentProcessId),
            "CommandLine", _policy.ProcessCommandLine ? p.CommandLine : string.Empty,
            "TargetUserSid", "S-1-0-0",
            "TargetUserName", "-",
            "TargetDomainName", "-",
            "TargetLogonId", "0x0",
            "ParentProcessName", p.ParentImage,
            "MandatoryLabel", p.IntegrityLevel == "High" ? "S-1-16-12288" : p.IntegrityLevel == "System" ? "S-1-16-16384" : "S-1-16-8192"));
    }

    private static string? ActivityGuid(AuthenticationAttempted a)
    {
        // The 4624 and 4672 of one logon share Correlation/ActivityID (WSEC-07).
        ulong high = a.LogonId * 0x9E3779B97F4A7C15UL;
        return "{" + new Guid(
            (int)(high >> 32),
            (short)(high >> 16),
            (short)high,
            (byte)(a.LogonId >> 56),
            (byte)(a.LogonId >> 48),
            (byte)(a.LogonId >> 40),
            (byte)(a.LogonId >> 32),
            (byte)(a.LogonId >> 24),
            (byte)(a.LogonId >> 16),
            (byte)(a.LogonId >> 8),
            (byte)a.LogonId).ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant() + "}";
    }

    /// <summary>Renders one record. <paramref name="notBefore"/> keeps a follow-up record (4672 after its 4624) behind the record it follows.</summary>
    private TimeSpan Emit(
        in ObservationEnvelope observation,
        SensorContext context,
        ushort eventId,
        byte version,
        ushort task,
        ulong keywords,
        System.Collections.Immutable.ImmutableArray<System.Collections.Generic.KeyValuePair<string, string>> data,
        string? activityId = null,
        TimeSpan? notBefore = null)
    {
        TimeSpan latency = Latency(context.Random, 200, 6000);
        if (notBefore is { } floor && latency <= floor)
        {
            latency = floor + Latency(context.Random, 40, 400);
        }

        SimInstant writeTime = observation.Time + latency;
        context.Write(
            Sink,
            new WindowsEventRecord
            {
                Source = SourceIds.WindowsSecurity,
                Timestamp = Stamp(writeTime),
                Provider = WindowsProviders.Security,
                EventId = eventId,
                Version = version,
                Level = 0,
                Task = task,
                Opcode = 0,
                Keywords = keywords,
                ActivityId = activityId,
                ExecutionProcessId = WriterProcessId,
                ExecutionThreadId = (uint)context.Random.NextInt32(1000, 9000),
                Channel = "Security",
                Computer = Computer,
                PayloadKind = EventPayloadKind.EventData,
                Data = data,
            },
            writeTime);
        return latency;
    }

    private void LogCleared(in ObservationEnvelope observation, SensorContext context, SecurityLogCleared cleared)
    {
        SimInstant writeTime = observation.Time + Latency(context.Random, 200, 6000);
        context.Write(
            Sink,
            new WindowsEventRecord
            {
                Source = SourceIds.WindowsSecurity,
                Timestamp = Stamp(writeTime),
                Provider = WindowsProviders.Eventlog,
                EventId = 1102,
                Version = 0,
                Level = 4,
                Task = 104,
                Opcode = 0,
                Keywords = 0x4020000000000000UL,
                ExecutionProcessId = WriterProcessId,
                ExecutionThreadId = (uint)context.Random.NextInt32(1000, 9000),
                Channel = "Security",
                Computer = Computer,
                PayloadKind = EventPayloadKind.UserData,
                UserDataElement = "LogFileCleared",
                UserDataNamespace = "http://manifests.microsoft.com/win/2004/08/windows/eventlog",
                Data = Fields(
                    "SubjectUserSid", cleared.ActorSid,
                    "SubjectUserName", cleared.ActorName,
                    "SubjectDomainName", _world.NetBiosDomain,
                    "SubjectLogonId", Hex.Lower(cleared.ActorLogonId)),
            },
            writeTime);
    }
}
