# Telemetry Sources Specification

| | |
|---|---|
| Status | Proposed |
| Scope | Source-specific schemas, rendering rules, consistency rules, validation strategy, and the realism verification register |
| Owners | AG-05 (Windows sources), AG-06 (Linux and network sources), AG-07 (cloud sources), AG-11 (serialization), AG-19 (verification and the register) |
| Code home | `Veyra.Core.Telemetry.<Family>` (typed records, schemas, validators, pivots), `Veyra.Exporters.<Format>` (serialization) |
| Related | [Simulation engine §7](../architecture/04-simulation-engine.md#7-sensors-records-and-evidence), [event correlation](event-correlation.md), [export and run layout](export-and-run-layout.md) |

Realism is Veyra's first priority. This document defines, for every source, what a
correct record looks like, how Veyra renders it, and how correctness is **verified**.
Anything that has not been confirmed against a reference is listed in the
[realism verification register](#10-realism-verification-register) (§10). A source whose
blocking register items are open ships as **preview**.

---

## 1. Source catalog

| Source ID | Native source | Native format(s) | Typical sinks | Phase |
|---|---|---|---|---|
| `windows.security` | Microsoft-Windows-Security-Auditing, `Security` channel | Event XML | `<host>/Security` | 1 |
| `windows.sysmon` | Sysinternals Sysmon, `Microsoft-Windows-Sysmon/Operational` | Event XML | `<host>/Sysmon` | 1 |
| `windows.terminalservices` | `TerminalServices-LocalSessionManager/Operational`, `TerminalServices-RemoteConnectionManager/Operational` | Event XML | `<host>/TS-LSM`, `<host>/TS-RCM` | 1 |
| `windows.system` | `System` channel: EventLog, Kernel-General, Kernel-Boot, Service Control Manager | Event XML | `<host>/System` | 1 (boot, shutdown, time change, service install only) |
| `dns.zeek` | Zeek `dns.log` | Zeek TSV, Zeek JSON | `<sensor>/dns` | 1 |
| `firewall.pfsense` | pfSense `filterlog` | Syslog (RFC 3164 or RFC 5424) with the filterlog CSV payload | `<fw>/filterlog` | 1 |
| `windows.powershell` | `Microsoft-Windows-PowerShell/Operational` (4103, 4104, 40961, 40962), `Windows PowerShell` (400, 403, 600) | Event XML | `<host>/PowerShell`, `<host>/WindowsPowerShell` | 2 |
| `windows.dns-server` | Microsoft-Windows-DNSServer analytical events | Event XML | `<dc>/DNSServer` | 2 |
| `linux.auth` | rsyslog `auth.log` (Debian, Ubuntu) or `secure` (RHEL family); journald export | Syslog text, journal JSON | `<host>/auth.log` | 2 |
| `firewall.netfilter` | Linux netfilter `LOG` target (including UFW) | Kernel syslog line | `<host>/kern.log` | 2 |
| `network.zeek` | Zeek `conn.log`, `http.log`, `ssl.log` | Zeek TSV, Zeek JSON | `<sensor>/conn`, … | 2 |
| `proxy.squid` | Squid `access.log` | Squid native format | `<proxy>/access.log` | 2 |
| `web.iis` | IIS | W3C extended log | `<host>/W3SVC1` | 2 |
| `web.apache`, `web.nginx` | Apache httpd, nginx | Combined log format, error log | `<host>/access.log` | 2 |
| `endpoint.ecs` | Vendor-neutral endpoint agent (process, network, file events) | ECS-shaped JSON lines | `<host>/endpoint` | 2 |
| `windows.taskscheduler` | `Microsoft-Windows-TaskScheduler/Operational` | Event XML | `<host>/TaskScheduler` | 3 |
| `windows.defender` | `Microsoft-Windows-Windows Defender/Operational` (detections of **inert surrogates** only) | Event XML | `<host>/Defender` | 3 |
| `linux.auditd` | Linux audit (`audit.log`) | auditd text records | `<host>/audit.log` | 3 |
| `mail.gateway` | Mail gateway and MTA logs, message trace | Postfix syslog lines, message-trace CSV | `<mx>/maillog` | 3 |
| `cloud.aws.cloudtrail` | AWS CloudTrail | CloudTrail JSON delivery files | `<account>/<region>` | 4 |
| `cloud.entra.signin`, `cloud.entra.audit` | Microsoft Entra ID sign-in and audit logs | Microsoft Graph JSON | `<tenant>/signIns`, `<tenant>/directoryAudits` | 4 |
| `cloud.m365.audit` | Microsoft 365 unified audit log | Management Activity API JSON | `<tenant>/audit` | 4 |
| `cloud.okta.systemlog` | Okta System Log | System Log API JSON (`LogEvent`) | `<org>/systemlog` | 4 |

A source is added only when it has a schema, a sensor profile, a validator, golden samples,
pivots, and register entries for every unverified claim (§2.4).

---

## 2. Common model

### 2.1 Typed records

Records are typed per **family**, not as dictionaries. Each family has one record type in
Core. Field values are typed (SIDs, addresses, GUIDs, instants). Formatting happens in
Exporters.

```csharp
namespace Veyra.Core.Telemetry.Windows;

/// <summary>A Windows event as written to a channel, before serialization.</summary>
public sealed record WindowsEventRecord : TelemetryRecord
{
    /// <summary>Provider name and GUID, for example Microsoft-Windows-Security-Auditing.</summary>
    public required EventProvider Provider { get; init; }

    /// <summary>Event identifier.</summary>
    public required ushort EventId { get; init; }

    /// <summary>Template version from the provider manifest for the host's OS build.</summary>
    public required byte Version { get; init; }

    /// <summary>Level (0 LogAlways for Security events, 4 Information for Sysmon).</summary>
    public required byte Level { get; init; }

    /// <summary>Task (for Security events, the audit subcategory).</summary>
    public required ushort Task { get; init; }

    /// <summary>Opcode.</summary>
    public required byte Opcode { get; init; }

    /// <summary>Keywords (Audit Success 0x8020000000000000, Audit Failure 0x8010000000000000).</summary>
    public required ulong Keywords { get; init; }

    /// <summary>Correlation activity identifier, when the provider sets one.</summary>
    public Guid? ActivityId { get; init; }

    /// <summary>Writer process and thread (for example lsass.exe for the Security log).</summary>
    public required uint ExecutionProcessId { get; init; }

    /// <summary>Writer thread identifier.</summary>
    public required uint ExecutionThreadId { get; init; }

    /// <summary>Channel name, for example "Security".</summary>
    public required string Channel { get; init; }

    /// <summary>Host DNS name as configured.</summary>
    public required string Computer { get; init; }

    /// <summary>System/Security UserID, when the provider records one.</summary>
    public Sid? UserId { get; init; }

    /// <summary>EventData values in manifest template order.</summary>
    public required EventDataValues Data { get; init; }
}
```

`EventRecordID` is **not** a field of the record. The sink assigns it at flush
([event correlation §3.1](event-correlation.md#31-veyra-run-scoped-identifiers)).

### 2.2 Source schemas

```csharp
namespace Veyra.Core.Telemetry;

/// <summary>Everything Veyra knows about one source's format.</summary>
public interface ISourceSchema
{
    /// <summary>Source identifier, for example "windows.security".</summary>
    SourceId Id { get; }

    /// <summary>Preview until every blocking register item for the source is verified.</summary>
    SourceMaturity Maturity { get; }

    /// <summary>Supported product versions or OS builds, each with its own field templates.</summary>
    ImmutableArray<SourceVersion> Versions { get; }

    /// <summary>Field definitions for one record kind (for example EventID 4624) in one version.</summary>
    RecordTemplate GetTemplate(RecordKindKey kind, SourceVersion version);

    /// <summary>Validator for structural and internal-consistency rules (VY4xxx).</summary>
    IRecordValidator CreateValidator(SourceVersion version);

    /// <summary>Analyst pivots this source supports.</summary>
    ImmutableArray<PivotRule> Pivots { get; }
}

/// <summary>One field in a record template.</summary>
public sealed record FieldDefinition(
    string Name,
    FieldType Type,
    FieldPresence Presence,      // Required, Optional, AbsentValue("-"), Empty
    string? FormatRule,          // for example "hex-lower-0x", "sid", "ipv4-mapped-ipv6"
    string? CorrelationRole);    // for example "LogonSession", "Process"; null if none
```

Templates per version come from **reference data** in
`src/Veyra.Core/Telemetry/<Family>/Templates/*.g.cs`, generated at build time from
checked-in manifest extracts (§2.4). They are never hand-maintained in two places.

### 2.3 Rendering conventions

| Concern | Rule |
|---|---|
| Timestamps | Each source uses its native clock, precision, time zone, and textual format (table in §2.5). Values are truncated, never rounded |
| Absent values | Native conventions: Windows `-` or `%%` inserts, Zeek `-` for unset and `(empty)` for empty sets, Squid `-`, ECS omits the field. Never `null` where the source does not write it |
| Numbers | Native radix and case: Security LUIDs and PIDs are lower-case hex (`0x2a7f31c`, `0x1a2c`). Sysmon `ProcessId` is decimal. Sysmon `LogonId` is upper-case hex ([VR-013](#10-realism-verification-register)) |
| Message inserts | Event XML keeps `%%1833`-style parameter inserts as the OS writes them. Rendered-message exports (CSV, text) resolve them through the provider message tables for en-US |
| Text | UTF-8 without BOM for text formats. Windows XML exports use UTF-8 with an XML declaration only where the native tool writes one ([export and run layout](export-and-run-layout.md)) |
| Line endings | LF for syslog, Zeek, web, proxy, and JSON lines. CRLF where the native producer writes CRLF (IIS W3C logs, Windows text exports) |
| Field order | Manifest or format order. JSON object key order follows the native producer where it is stable, otherwise the documented schema order |

### 2.4 Verification methodology

Every claim about a format is backed by one of these sources of evidence, in order of
preference:

| Level | Method | Who and how | Output |
|---|---|---|---|
| E1 | **Manifest extraction.** Windows providers: `wevtutil gp <provider> /ge /gm /f:xml` on reference installs of each supported OS build gives event IDs, versions, field templates, tasks, opcodes, keywords, and message strings | AG-19, manually, on team-owned reference VMs. Veyra never performs this automatically | Checked-in extracts under `reference/manifests/<os-build>/`. Templates are generated from them |
| E2 | **Reference capture.** Short scripted activity on reference systems (logon, RDP, SSH, DNS, HTTP), with the resulting native logs captured and **reduced to structure**: field names, order, formats, value shapes. No raw third-party logs are committed | AG-19, manually, with an activity checklist per source | Structure fixtures and VR evidence notes |
| E3 | **Vendor documentation.** Microsoft Learn event pages, Sysinternals Sysmon documentation and schema output (`sysmon -s`), Zeek, Squid, pfSense, AWS, Microsoft Graph, and Okta references | Author of the source implementation | Citation in the VR item |
| E4 | **Public corpora.** Only corpora whose license permits analysis. They are used to compare **structure and distributions**, never copied into Veyra | AG-19, after a license check recorded in the VR item. Downloads need owner approval | Statistics in the verification note |
| E5 | **Parser conformance.** Generated output parses without errors or warnings in the native or widely used readers (Windows Event Viewer import for EVTX, Zeek log readers, Squid log analyzers) | Manual lab check per release. Never automated in CI against downloaded tools | Conformance checklist in the release notes |

A claim verified only at level E3 stays **Open** for formats whose real output is known
to differ from documentation. Windows event versions and field templates are examples.

**Validation in code.** Every source has:

1. a **structural validator** (VY4xxx) that checks each record against its template:
   presence, types, formats, enumerations, and lengths;
2. **internal-consistency rules**, for example "4624 logon type 3 has `ProcessId` `0x0`
   and `ProcessName` `-`", or "4625 `Status` and `SubStatus` combinations are drawn from the
   documented table";
3. **golden samples**: Verify snapshot tests of serialized records for each event kind and
   version ([testing](../architecture/09-testing-and-validation.md));
4. **distribution checks**: per-source volume and mix targets (for example events per user
   per day, logon-type mix, DNS queries per host per hour) declared in the sensor profile
   and measured in the validation report;
5. **expert review** against the realism rubric (QA-1) for every phase release.

### 2.5 Timestamp formats

| Source | Field | Clock | Precision | Example |
|---|---|---|---|---|
| Windows event XML | `System/TimeCreated/@SystemTime` | Host, UTC | 100 ns ([VR-011](#10-realism-verification-register)) | `2026-03-03T14:41:13.1234567Z` |
| Sysmon | `UtcTime` (EventData) | Host, UTC | 1 ms | `2026-03-03 14:41:13.123` |
| Syslog RFC 3164 (traditional) | Header | Host, local, no year, no offset | 1 s | `Mar  3 08:41:13` |
| Syslog high-precision (rsyslog `RSYSLOG_FileFormat`) | Header | Host, local with offset | 1 µs | `2026-03-03T08:41:13.123456-06:00` |
| Zeek | `ts` | Sensor, Unix epoch | 1 µs | `1772548873.123456` |
| Squid | Column 1 | Proxy, Unix epoch | 1 ms | `1772548873.123` |
| IIS W3C | `date`, `time` | Server, UTC | 1 s | `2026-03-03 14:41:13` |
| Apache, nginx (combined) | `%t` | Server, local with offset | 1 s | `[03/Mar/2026:08:41:13 -0600]` |
| ECS | `@timestamp` | Agent host, UTC | 1 ms | `2026-03-03T14:41:13.123Z` |
| CloudTrail | `eventTime` | Service, UTC | 1 s | `2026-03-03T14:41:13Z` |
| Entra (Graph) | `createdDateTime` | Service, UTC | Per [VR-039](#10-realism-verification-register) | `2026-03-03T14:41:13Z` |
| Okta | `published` | Service, UTC | 1 ms | `2026-03-03T14:41:13.123Z` |

---

## 3. Windows Security (`windows.security`)

### 3.1 Supported versions

Windows 10 22H2, Windows 11 23H2/24H2/25H2, Windows Server 2016/2019/2022/2025. Builds come
from the dated OS catalog. Each build maps to a manifest extract (E1). Until the extract for
a build is checked in, that build's Security events are **preview**.

### 3.2 Audit policy drives emission

Sensors emit an event only when the host's effective **advanced audit policy** enables its
subcategory for success or failure. Profiles in content mirror real baselines:

| Profile | Meaning |
|---|---|
| `windows-default` | The OS defaults (for example, Logon success and failure, but no Process Creation and no command line) |
| `baseline-recommended` | Microsoft-recommended auditing for member servers and workstations |
| `dc-enhanced` | Domain controller auditing with Kerberos, credential validation, directory service changes, and account management |
| `verbose-lab` | Everything relevant, including process creation with command lines and Filtering Platform connections |

Learners therefore see real visibility gaps: with `windows-default`, there is no 4688.

### 3.3 Event coverage (Phase 1)

| Event | Subcategory (Task) | Key consistency rules |
|---|---|---|
| 4608, 4616 | Security State Change | 4608 at boot. 4616 when the host clock steps, with old and new times |
| 4624, 4625 | Logon | Field set per §3.4. 4625 `Status`/`SubStatus`/`FailureReason` combination from the failure branch |
| 4634, 4647 | Logoff | 4647 only for user-initiated logoff of interactive sessions. 4634 for every session end |
| 4648 | Logon | Explicit credentials (runas, mapped drive with other credentials) |
| 4672 | Special Logon | Privileges list derived from the account's effective rights |
| 4688, 4689 | Process Creation / Termination | Command line only when the policy setting is enabled. `TokenElevationType` `%%1936`/`%%1937`/`%%1938`. `MandatoryLabel` SID |
| 4720–4726, 4738, 4740, 4767 | User Account Management | Logged on the DC that made the change. 4738 lists changed attributes |
| 4728/4729, 4732/4733, 4756/4757 | Security Group Management | Group scope decides the event ID |
| 4768, 4769, 4770, 4771 | Kerberos Authentication Service / Service Ticket Operations | On DCs. `TicketEncryptionType` from account and DC policy. `IpAddress` IPv4-mapped. Fields per build ([VR-002](#10-realism-verification-register)) |
| 4776 | Credential Validation | On DCs for domain accounts and on member hosts for local accounts |
| 4778, 4779 | Other Logon/Logoff Events | RDP reconnect and disconnect |
| 4800, 4801 | Other Logon/Logoff Events | Workstation lock and unlock |
| 5140, 5145 | File Share / Detailed File Share | `ShareName` `\\*\Finance`, `ShareLocalPath` `\??\D:\Shares\Finance` |
| 5156, 5158 | Filtering Platform Connection | Volume-heavy. Only in `verbose-lab` |

### 3.4 Example: 4624, network logon through NTLM (Windows Server 2022)

```xml
<Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
  <System>
    <Provider Name="Microsoft-Windows-Security-Auditing" Guid="{54849625-5478-4994-a5ba-3e3b0328c30d}" />
    <EventID>4624</EventID>
    <Version>2</Version>
    <Level>0</Level>
    <Task>12544</Task>
    <Opcode>0</Opcode>
    <Keywords>0x8020000000000000</Keywords>
    <TimeCreated SystemTime="2026-03-03T14:52:07.4419027Z" />
    <EventRecordID>4823117</EventRecordID>
    <Correlation ActivityID="{0A4C6B2E-A97D-0002-3B6E-4C0A7DA9DC01}" />
    <Execution ProcessID="712" ThreadID="5148" />
    <Channel>Security</Channel>
    <Computer>HV-RDS-01.corp.harborview.internal</Computer>
    <Security />
  </System>
  <EventData>
    <Data Name="SubjectUserSid">S-1-0-0</Data>
    <Data Name="SubjectUserName">-</Data>
    <Data Name="SubjectDomainName">-</Data>
    <Data Name="SubjectLogonId">0x0</Data>
    <Data Name="TargetUserSid">S-1-5-21-3218734502-1950394712-2849911187-1187</Data>
    <Data Name="TargetUserName">maria.lopez</Data>
    <Data Name="TargetDomainName">HARBORVIEW</Data>
    <Data Name="TargetLogonId">0x1f3c9a2</Data>
    <Data Name="LogonType">3</Data>
    <Data Name="LogonProcessName">NtLmSsp </Data>
    <Data Name="AuthenticationPackageName">NTLM</Data>
    <Data Name="WorkstationName">-</Data>
    <Data Name="LogonGuid">{00000000-0000-0000-0000-000000000000}</Data>
    <Data Name="TransmittedServices">-</Data>
    <Data Name="LmPackageName">NTLM V2</Data>
    <Data Name="KeyLength">128</Data>
    <Data Name="ProcessId">0x0</Data>
    <Data Name="ProcessName">-</Data>
    <Data Name="IpAddress">198.51.100.23</Data>
    <Data Name="IpPort">0</Data>
    <Data Name="ImpersonationLevel">%%1833</Data>
    <Data Name="RestrictedAdminMode">-</Data>
    <Data Name="TargetOutboundUserName">-</Data>
    <Data Name="TargetOutboundDomainName">-</Data>
    <Data Name="VirtualAccount">%%1843</Data>
    <Data Name="TargetLinkedLogonId">0x0</Data>
    <Data Name="ElevatedToken">%%1843</Data>
  </EventData>
</Event>
```

Rules visible in this example: the `NtLmSsp ` logon process name has a trailing space, as
the OS writes it. Network logons have a null subject, `ProcessId` `0x0`, and `ProcessName`
`-`. NTLM logons have the all-zero `LogonGuid`. The field set, `Version`, and `Task` values
are subject to [VR-001](#10-realism-verification-register) for each build.

### 3.5 Consistency rules (excerpt)

| Rule | Statement |
|---|---|
| WSEC-01 | `LogonType` ↔ `LogonProcessName` ↔ `AuthenticationPackageName` combinations come from the documented table: 2 `User32 `/Negotiate, 3 `NtLmSsp `/NTLM or `Kerberos`/Kerberos, 5 `Advapi`/Negotiate, 10 `User32 `/Negotiate, 11 cached. Exact padding of each name per [VR-001](#10-realism-verification-register) |
| WSEC-02 | `LmPackageName` is `NTLM V1` or `NTLM V2` only for NTLM. `KeyLength` is 0 for Kerberos |
| WSEC-03 | `IpAddress`/`IpPort`: `-`/`-` for local interactive logons, `127.0.0.1`/`0` for loopback, the source for network logons |
| WSEC-04 | 4625 `Status`/`SubStatus` pairs and `FailureReason` inserts match the failure branch ([VR-003](#10-realism-verification-register)) |
| WSEC-05 | 4672 follows the 4624 of a privileged account with identical timestamp second and the same LUID |
| WSEC-06 | `Execution/@ProcessID` is the LSASS PID of that boot on that host |
| WSEC-07 | The 4624 and 4672 of one logon share the `Correlation/@ActivityID` ([VR-011](#10-realism-verification-register)) |

---

## 4. Sysmon (`windows.sysmon`)

### 4.1 Supported versions

Standalone Sysinternals Sysmon **v15.x** (current releases report v15.2x;
[VR-019](#10-realism-verification-register)) with its schema version, on Windows 10/11 and
Server 2016+. Native Windows Sysmon (announced for upcoming Windows 11 and Windows Server
releases) is **not** modeled until its provider name, channel, and schema are verified.

### 4.2 Configuration profiles

Real Sysmon deployments filter heavily, so coverage and volume depend on the configuration.
Veyra's profiles are **authored for Veyra** (not copies of community configurations) and
express include and exclude rules per event type:

| Profile | Character |
|---|---|
| `sysmon-minimal` | Process create and terminate, network connections for script engines and LOLBins, DNS for non-browser processes |
| `sysmon-balanced` | Adds file creation in user-writable and startup paths, registry run keys, process access to LSASS, and image loads for a short list of DLLs |
| `sysmon-verbose-lab` | Broad coverage for teaching, with high volume |

### 4.3 Event coverage and fields (Phase 1)

| EID | Name | Fields (template order) |
|---|---|---|
| 1 | Process Create | RuleName, UtcTime, ProcessGuid, ProcessId, Image, FileVersion, Description, Product, Company, OriginalFileName, CommandLine, CurrentDirectory, User, LogonGuid, LogonId, TerminalSessionId, IntegrityLevel, Hashes, ParentProcessGuid, ParentProcessId, ParentImage, ParentCommandLine, ParentUser |
| 3 | Network connection | RuleName, UtcTime, ProcessGuid, ProcessId, Image, User, Protocol, Initiated, SourceIsIpv6, SourceIp, SourceHostname, SourcePort, SourcePortName, DestinationIsIpv6, DestinationIp, DestinationHostname, DestinationPort, DestinationPortName |
| 5 | Process terminated | RuleName, UtcTime, ProcessGuid, ProcessId, Image, User |
| 11 | File created | RuleName, UtcTime, ProcessGuid, ProcessId, Image, TargetFilename, CreationUtcTime, User |
| 22 | DNS query | RuleName, UtcTime, ProcessGuid, ProcessId, QueryName, QueryStatus, QueryResults, Image, User |

Field sets, event versions, and value formats (`Hashes` order, `QueryResults` syntax,
`LogonId` case) are [VR-013](#10-realism-verification-register) items, checked against
`sysmon -s` schema output (E3) and reference capture (E2). GUID structure is
[VR-014](#10-realism-verification-register).

### 4.4 Consistency rules (excerpt)

| Rule | Statement |
|---|---|
| SYS-01 | `UtcTime` of EID 1 ≤ every other event's `UtcTime` for the same `ProcessGuid`. EID 5 is last |
| SYS-02 | `Hashes` lists exactly the algorithms the profile configures, in Sysmon's output order |
| SYS-03 | `OriginalFileName`, `Company`, `Product`, `Description`, and `FileVersion` come from the software catalog entry of the installed build, or `-` for files without version resources |
| SYS-04 | `IntegrityLevel` is one of `Low`, `Medium`, `High`, `System`, consistent with the token |
| SYS-05 | EID 3 `Initiated` is `true` for outbound connections. `SourceHostname`/`DestinationHostname` are filled only when resolution would succeed ([VR-016](#10-realism-verification-register)) |

---

## 5. Remote Desktop and System channels (`windows.terminalservices`, `windows.system`)

| Channel | Events (Phase 1) | Notes |
|---|---|---|
| RemoteConnectionManager/Operational | 261 (listener received a connection), 1149 (user authentication succeeded) | 1149 carries user, domain, and source address ([VR-026](#10-realism-verification-register)) |
| LocalSessionManager/Operational | 21 logon, 22 shell start, 23 logoff, 24 disconnect, 25 reconnect, 39/40 disconnect reasons | `SessionID`, `User` as `DOMAIN\user`, `Address` (source or `LOCAL`) |
| System | 6005/6006 (Event Log service start and stop), 6013 (uptime), Kernel-General 12/13 (OS start and shutdown time), Kernel-General 1 (time change), Service Control Manager 7045 (service installed), 7036 (state changes, volume-limited) | Boot sequence anchors LUID and PID scopes for analysts |

---

## 6. PowerShell (`windows.powershell`, Phase 2)

| Event | Meaning | Rules |
|---|---|---|
| 4104 | Script block logging | Emitted when script block logging is enabled by policy, **or** automatically at level Warning for blocks that the engine flags as suspicious. Large blocks are split across several events with `MessageNumber`/`MessageTotal` and one `ScriptBlockId` ([VR-020](#10-realism-verification-register)) |
| 4103 | Module logging | `ContextInfo` and `Payload` text blocks ([VR-021](#10-realism-verification-register)) |
| 40961/40962 | Console starting and ready | Paired per host process |
| 400/403/600 | Windows PowerShell engine lifecycle (classic log) | `HostApplication` shows the command line, including encoded commands |

Script text comes from **inert content templates** (administration scripts, benign
automation, and scenario surrogates that show intent without working functionality,
[synthetic data policy](synthetic-data-policy.md)). PowerShell 7 writes to
`PowerShellCore/Operational`, which is a separate sink when installed
([VR-022](#10-realism-verification-register)).

---

## 7. Linux (`linux.auth` Phase 2, `linux.auditd` Phase 3)

### 7.1 Distribution defaults

| Distribution | Authentication log | Default format |
|---|---|---|
| Ubuntu 24.04 LTS | `/var/log/auth.log` (rsyslog) | High-precision RFC 3339 timestamps ([VR-027](#10-realism-verification-register)) |
| Debian 12/13 | journald only by default (no `auth.log` unless rsyslog is installed) | Journal export JSON |
| RHEL 9 family | `/var/log/secure` (rsyslog) | Traditional format ([VR-027](#10-realism-verification-register)) |

### 7.2 Message families (examples)

```text
2026-03-03T08:41:13.482117-06:00 hv-web01 sshd[48211]: Accepted publickey for deploy from 10.20.4.77 port 51544 ssh2: ED25519 SHA256:q3B8vR1mZ0tYwK5nL7pXc2JdH9sE4fUaG6iO0hTyQlM
2026-03-03T08:41:13.489530-06:00 hv-web01 sshd[48211]: pam_unix(sshd:session): session opened for user deploy(uid=1001) by (uid=0)
2026-03-03T08:41:13.512044-06:00 hv-web01 systemd-logind[812]: New session 4127 of user deploy.
2026-03-03T08:42:02.104377-06:00 hv-web01 sudo:   deploy : TTY=pts/0 ; PWD=/home/deploy ; USER=root ; COMMAND=/usr/bin/systemctl restart nginx
2026-03-03T08:42:02.106913-06:00 hv-web01 sudo: pam_unix(sudo:session): session opened for user root(uid=0) by deploy(uid=1001)
```

Message templates are versioned per package version (OpenSSH, sudo, PAM, systemd) in the
platform catalog ([VR-028](#10-realism-verification-register),
[VR-029](#10-realism-verification-register)). The SSH key fingerprint above is a synthetic,
non-key value. Generated fingerprints never derive from real keys.

### 7.3 auditd (Phase 3)

Records of one event share the `msg=audit(<epoch>.<ms>:<serial>)` stamp: `SYSCALL`, `EXECVE`
(arguments hex-encoded when they contain spaces or special characters), `CWD`, `PATH`, and
`PROCTITLE` (hex-encoded). Rule keys (`key="..."`) come from the audit profile.

---

## 8. Network, proxy, and web sources

### 8.1 Zeek (`dns.zeek` Phase 1, `network.zeek` Phase 2)

TSV output reproduces Zeek's header block exactly (`#separator \x09`, `#set_separator`,
`#empty_field`, `#unset_field`, `#path`, `#open`, `#fields`, `#types`, and a `#close` trailer
at rotation). JSON output writes one object per line with Zeek's key names (`id.orig_h`).

`dns.log` fields: `ts uid id.orig_h id.orig_p id.resp_h id.resp_p proto trans_id rtt query
qclass qclass_name qtype qtype_name rcode rcode_name AA TC RD RA Z answers TTLs rejected`.
The field list is pinned per Zeek release ([VR-032](#10-realism-verification-register)).
Rules: `rtt` is unset (`-`) when no reply was seen. `answers` and `TTLs` are parallel
vectors. NXDOMAIN has `rcode` 3 and no answers.

### 8.2 pfSense filterlog (`firewall.pfsense`, Phase 1)

```text
<134>1 2026-03-03T08:52:05.481927-06:00 fw-edge-01.harborview.internal filterlog 51827 - - 77,,,1000000103,igb0,match,pass,in,4,0x0,,117,48211,0,DF,6,tcp,52,198.51.100.23,10.20.1.15,51234,3389,0,S,2093117721,,64240,,mss;nop;wscale;nop;nop;sackOK
```

The CSV payload follows the documented raw filter log format: rule number, sub-rule,
anchor, tracker ID, interface, reason, action, direction, IP version, then IP-version and
protocol-specific fields ([VR-035](#10-realism-verification-register)). The syslog header
follows the firewall's configured log format: RFC 3164 by default, or RFC 5424 as shown above. Only rules
with logging enabled produce entries. The default block rule logs, and pass rules log only
when configured.

### 8.3 Squid (`proxy.squid`, Phase 2)

```text
1772548873.123    245 10.20.4.31 TCP_TUNNEL/200 5321 CONNECT portal.vendorhub.example:443 maria.lopez HIER_DIRECT/203.0.113.80 -
```

Native format: time, elapsed ms, client, result code/status, bytes, method, URL, user,
hierarchy/peer, content type ([VR-034](#10-realism-verification-register)).

### 8.4 Web servers (Phase 2)

| Server | Format | Notable rules |
|---|---|---|
| IIS 10 | W3C extended with the default field set; directives `#Software`, `#Version`, `#Date`, `#Fields` at each file start | UTC timestamps. User agent with `+` instead of spaces. `sc-substatus` and `sc-win32-status` consistent with `sc-status` ([VR-037](#10-realism-verification-register)) |
| Apache httpd | Combined log format | `%b` is `-` for zero bytes |
| nginx | Combined log format | `$body_bytes_sent` is `0` for zero bytes |

### 8.5 Endpoint process telemetry (`endpoint.ecs`, Phase 2)

A vendor-neutral endpoint agent stream shaped after the Elastic Common Schema (ECS):
`@timestamp`, `event.kind`, `event.category`, `event.type`, `event.action`, `host.*`,
`user.*`, `process.entity_id`, `process.pid`, `process.executable`, `process.command_line`,
`process.args`, `process.hash.*`, `process.parent.*`, and `agent.*`. It lets learners
practice with ECS-style data without impersonating a specific vendor's product. The ECS
version is pinned ([VR-045](#10-realism-verification-register)).

---

## 9. Cloud and SaaS sources (Phase 4)

| Source | Schema basis | Notable realism rules |
|---|---|---|
| CloudTrail | CloudTrail record contents (`eventVersion`, `userIdentity`, `eventTime`, `eventSource`, `eventName`, `awsRegion`, `sourceIPAddress`, `userAgent`, `requestParameters`, `responseElements`, `requestID`, `eventID`, `readOnly`, `eventType`, `managementEvent`, `recipientAccountId`, `eventCategory`, `tlsDetails`, `sessionCredentialFromConsole`) | Delivery files per region every few minutes, gzip JSON with a `Records` array, AWS path and file-name conventions. Records within a file are not strictly ordered ([VR-038](#10-realism-verification-register)) |
| Entra sign-in and audit | Microsoft Graph `signIn` and `directoryAudit` resources | `correlationId` shared within a flow. `status.errorCode` values from documented AADSTS codes. Conditional Access results consistent with tenant policies ([VR-039](#10-realism-verification-register)) |
| Microsoft 365 unified audit | Management Activity API common schema plus workload schemas | `RecordType`, `Operation`, `Workload` combinations from the documented catalog |
| Okta System Log | `LogEvent` object | `eventType` catalog, `outcome.result`, `transaction`, `authenticationContext`, `securityContext` ([VR-040](#10-realism-verification-register)) |

Tenant and account identifiers use synthetic values in platform-correct formats, for
example 12-digit AWS account IDs and GUID tenant IDs generated from the run's streams and
checked against the deny list ([synthetic data policy §3](synthetic-data-policy.md#3-reserved-namespaces)).

---

## 10. Realism verification register

**Status values.** *Open*: not yet verified against reference output; the affected source
or version ships as preview. *Verified*: confirmed at level E1 or E2 (§2.4), with an
evidence note under `reference/verification/VR-xxx.md`. All items are **Open** at design
time. **Blocks** is the phase whose release requires the item to be verified.

| ID | Source | Claim to verify | Planned evidence | Blocks |
|---|---|---|---|---|
| VR-001 | windows.security | Field set, field order, and `Version` of 4624/4625/4634/4648/4672/4688/4689 per supported OS build | E1 manifests, E2 capture | 1 |
| VR-002 | windows.security | 4768/4769/4770/4771 field sets on DCs, including fields added by 2025 Kerberos servicing updates; `TicketEncryptionType` values by account and DC configuration | E1, E2, E3 | 1 |
| VR-003 | windows.security | 4625 `Status`/`SubStatus`/`FailureReason` combinations per failure cause | E3, E2 | 1 |
| VR-004 | windows.security, terminalservices | RDP with NLA: success emits 4624 type 3 then type 10; failed NLA emits 4625 type 3 and no type 10 | E2 | 1 |
| VR-005 | windows.security | 4688 field set and command-line inclusion setting; `TokenElevationType` and `MandatoryLabel` values | E1, E2 | 1 |
| VR-006 | windows.security | 4672 privilege lists per group membership and OS build | E2 | 1 |
| VR-007 | windows.security, all channels | Plausible `EventRecordID` magnitudes by host role and age; Security log default size and wrap behavior (for evidence) | E2, E4 | 1 |
| VR-008 | windows.security | 4740 location (PDC emulator and processing DC) and `CallerComputerName` semantics | E3, E2 | 1 |
| VR-009 | windows.security | 4776 fields and status codes for NTLM pass-through validation | E1, E2 | 1 |
| VR-010 | windows.security | Account and group management event field sets; 4738 changed-attribute rendering | E1, E2 | 1 |
| VR-011 | Windows XML | `System` element: provider GUIDs, `TimeCreated` fractional digits, `Correlation` presence per event, `Execution` IDs, `Security` element | E2 | 1 |
| VR-012 | AD | `lastLogonTimestamp` updates only when the stored value is older than `ms-DS-Logon-Time-Sync-Interval` (14 days) minus a random 0–5 days | E3 | 3 |
| VR-013 | windows.sysmon | Event field sets and versions for EIDs 1, 3, 5, 11, 22 (Phase 1) and others later; value formats (`Hashes`, `QueryResults`, `LogonId` case, GUID case) | E3 (`sysmon -s`), E2 | 1 |
| VR-014 | windows.sysmon | Internal structure of `ProcessGuid` and `LogonGuid` (host-constant prefix, creation time, LUID embedding) | E2 | 1 |
| VR-015 | windows.sysmon | Which DNS lookups EID 22 records (cache hits, applications with their own resolvers) | E2 | 1 |
| VR-016 | windows.sysmon | EID 3 hostname fields: when they are filled and with what | E2 | 1 |
| VR-017 | windows.sysmon | EID 7, 10, 12–14, 23, 26 field sets and typical configuration filters | E3, E2 | 2 |
| VR-018 | windows.sysmon | `RuleName` rendering with and without named rules | E2 | 1 |
| VR-019 | windows.sysmon | Current standalone Sysmon version and schema; native Windows Sysmon provider, channel, and differences | E3 | 2 |
| VR-020 | windows.powershell | 4104 splitting threshold, levels, and the automatic suspicious-block logging list | E2, E3 | 2 |
| VR-021 | windows.powershell | 4103 `ContextInfo`/`Payload` layout | E2 | 2 |
| VR-022 | windows.powershell | Windows PowerShell 5.1 versus PowerShell 7 channels and event sets | E3, E2 | 2 |
| VR-023 | Windows, Linux | Host allocators: Windows PID allocation and reuse, Linux PID and TID sequencing, ephemeral port selection | E2 | 1 |
| VR-024 | Windows | LUID growth over uptime by host role | E2 | 1 |
| VR-025 | Windows | Process lineage catalog entries (service hosts, task launches, WMI, remoting, console hosts) per OS build | E2 | 1 |
| VR-026 | terminalservices | RCM and LSM event sequences, fields, and session ID assignment on workstations and servers | E2 | 1 |
| VR-027 | linux.auth | Default authentication log location and timestamp format on Ubuntu 24.04, Debian 12/13, and RHEL 9 | E2, E3 | 2 |
| VR-028 | linux.auth | OpenSSH message templates per version, including the `sshd-session` process name from 9.8 and penalty messages | E2, E3 | 2 |
| VR-029 | linux.auth | sudo, PAM, cron, and systemd-logind message templates and session numbering | E2 | 2 |
| VR-030 | Windows | Time synchronization: standalone polling interval per build; domain hierarchy polling and step thresholds | E3, E2 | 1 |
| VR-031 | Windows, Linux | Task Scheduler and cron behavior across DST gaps and overlaps | E3, E2 | 3 |
| VR-032 | network.zeek | Field sets of `dns.log`, `conn.log`, `http.log`, `ssl.log` for the pinned Zeek release; `uid` format | E3, E2 | 1 |
| VR-033 | network | Community ID v1 output matches the specification's test vectors | E3 (test vectors) | 2 |
| VR-034 | proxy.squid | Native `access.log` fields, result codes, and user rendering per authentication scheme | E3, E2 | 2 |
| VR-035 | firewall.pfsense | filterlog CSV fields per version; which address the log shows for port-forwarded traffic | E3, E2 | 1 |
| VR-036 | windows.dns-server | DNS server analytical event fields | E1, E2 | 2 |
| VR-037 | web.iis, web.apache, web.nginx | Default W3C field set and status/substatus combinations; combined format details | E3, E2 | 2 |
| VR-038 | cloud.aws.cloudtrail | Record fields per `eventVersion`; delivery cadence, file naming, and ordering | E3 | 4 |
| VR-039 | cloud.entra.* | Graph `signIn`/`directoryAudit` fields, timestamp precision, error codes | E3 | 4 |
| VR-040 | cloud.okta.systemlog | `LogEvent` fields and `eventType` catalog | E3 | 4 |
| VR-041 | evidence | NTFS timestamp update rules, including last-access update defaults per build | E3, E2 | 3 |
| VR-042 | evidence | Scheduled task XML format and storage location | E2 | 3 |
| VR-043 | evidence | PSReadLine history location, contents, and filtering of sensitive lines | E3, E2 | 3 |
| VR-044 | mail.gateway | `Received` chains, header order, Message-ID formats for the modeled MTAs | E2 | 3 |
| VR-045 | endpoint.ecs | Pinned ECS version and the process, network, and file field sets used | E3 | 2 |

New items take the next free number. Items are never renumbered or reused.
