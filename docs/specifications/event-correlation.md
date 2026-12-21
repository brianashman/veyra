# Event Correlation Specification

| | |
|---|---|
| Status | Proposed |
| Deliverable | 5. Event correlation specification |
| Owners | AG-04 Simulation Engine (invariants, validators), platform agents AG-05/06/07 (native identifier allocators, representation rules), AG-19 Quality & Realism Lab (validation reports) |
| Code home | `Veyra.Core.Correlation`, allocators in `Veyra.Core.Platforms.*`, validators in `Veyra.Core.Correlation.Validation` |
| Related | [Simulation engine](../architecture/04-simulation-engine.md), [telemetry sources](telemetry-sources.md), [domain model](../architecture/03-domain-model.md) |

---

## 1. Purpose

Analysts investigate by **pivoting**: from a firewall entry to a DNS answer, a process, a
logon session, an account, and a file. Pivots only work if every source agrees on
identifiers, names, timestamps, and relationships, **in the native representation of
each source**. This specification defines:

- the identifiers Veyra assigns and the native identifiers it allocates (§3);
- the correlation dimensions and the representation rules per source (§4);
- numbered correlation invariants that every run must satisfy (§5);
- the pivots an analyst can perform using only record fields (§6);
- the contracts (§7), the validation process (§8), the acceptance tests (§9), and ownership (§10).

## 2. Principles

1. **Correlation by construction.** Records that refer to the same thing render the same
   runtime object. One `LogonSession` instance supplies the LUID to every 4624, 4672,
   4688, Sysmon event, and 4634 on that host. Sensors never generate identifiers
   independently.
2. **Two layers of correlation.**
   - **Ground truth**: exact links through provenance (record → observation → action →
     activity → scenario step). Instructors, validators, and answer keys use it.
   - **Observable correlation**: joins that an analyst can derive from native fields
     alone, such as `Computer` plus `TargetLogonId`, a 5-tuple plus a time window, or
     `ProcessGuid`. The learner workbench uses only this layer.
3. **Native fidelity beats convenience.** If a real source loses information, Veyra loses
   it too. NAT hides internal addresses from external servers. NTLM logons carry an
   all-zero `LogonGuid`. Syslog has no record identifiers. Veyra never adds helper fields
   to native formats.
4. **Every claim is checkable.** Each invariant in §5 has a streaming validator. Each pivot
   in §6 has a measured recall and precision against ground truth.

---

## 3. Identifiers

### 3.1 Veyra run-scoped identifiers

These identifiers exist for provenance, diagnostics, the workbench index, and answer keys.
They never appear inside native record formats.

| Identifier | Allocation | Display form | Notes |
|---|---|---|---|
| `ActivityId` | Global 64-bit counter, in scheduling order on the engine thread | `act-00000001a2f3` (12 hex) | Deterministic because the engine is single-threaded and the queue order is total |
| `ActionId` | Global 64-bit counter, in execution order | `acn-0000004c19be` | |
| `ObservationId` | Global 64-bit counter, in emission order | `obs-0000009a7d10` | |
| `RecordId` | `(SinkId.Value << 40) \| SinkSequence`, assigned when the sink flushes | `r-000039-00000a41f2` (`r-<sink:6 hex>-<seq:10 hex>`) | 24-bit sink ordinal (up to 16.7 million sinks per world) and 40-bit sequence (about 1.1 × 10¹² records per sink) |
| `WorldChangeId` | Global counter. Pre-history changes come first | `chg-00001234` | |
| `CausalPath` | Random stream path of the causing behavior plus ordinals | `behavior/person-000042/2026-03-03#3.2` | Stable **across runs** when the cause is unaffected by a change. Used for run comparison (§3.4) |

`SinkSequence` starts at 0 for the first record written during warm-up. Learner-visible
sequence fields, such as `EventRecordID`, are `InitialOffset + SinkSequence`. That keeps
them realistic, because sequences never restart at T0 (see
[simulation engine §2.1](../architecture/04-simulation-engine.md#21-timeline-phases)).

### 3.2 Native identifier allocation

Native identifiers are allocated by **platform allocators** in `Veyra.Core.Platforms.*`.
They draw only from registered random streams (`native-id/…` and `host/<host>/<allocator>`).

| Identifier | Platform | Allocation rule | Scope and uniqueness | Verification |
|---|---|---|---|---|
| Domain SID `S-1-5-21-a-b-c` | AD, local SAM | Three uniformly random 32-bit sub-authorities from `native-id/sid/<directory>` | Per directory | — |
| RID | AD | Per-DC **RID pools** of 500 (the default pool size). Within one pool, RIDs increase with creation time. Most creations come from the DC the administrators use, so ranges interleave as in real domains | Per domain | DM-INV-002 |
| `objectGUID`, `MachineGuid` | AD, Windows | UUID version 4 from the entity's stream | Global | — |
| Logon ID (LUID) | Windows | Per boot. Well-known values: `0x3E7` SYSTEM, `0x3E4` NETWORK SERVICE, `0x3E5` LOCAL SERVICE. Others come from a monotonic counter that also advances between logons, because LUIDs are allocated for other objects too. The advance rate is sampled per host | Per host per boot | [VR-024](telemetry-sources.md#10-realism-verification-register) |
| `LogonGuid` (Security log) | Windows | For Kerberos logons, the GUID shared by the client's 4624 and the DC's 4769 for the ticket used. For NTLM and local logons, `{00000000-0000-0000-0000-000000000000}` | Per Kerberos logon | VR-001 |
| Sysmon `ProcessGuid`, `LogonGuid` | Windows + Sysmon | Observed structure: 4 bytes constant per host (derived from `MachineGuid`), 4 bytes creation time in Unix seconds (little-endian), and 8 bytes that are unique per boot. For `LogonGuid`, the last 8 bytes are the LUID in little-endian (so LUID `0x3E7` appears as `…-e703-000000000000`) | Per host | [VR-014](telemetry-sources.md#10-realism-verification-register) (structure **unverified** until checked against reference output) |
| Process ID | Windows | Multiples of 4, allocated from a free list that favors recently freed low values. Quick reuse after exit | Per host, among live processes | [VR-023](telemetry-sources.md#10-realism-verification-register) |
| Process ID | Linux | Sequential from the last PID up to `pid_max` (4194304 on current 64-bit systemd distributions), then wraps, skipping live PIDs. Threads consume PIDs too, so gaps are sampled | Per host, among live tasks | VR-023 |
| Thread ID (event `Execution/ThreadID`) | Windows | Per-process pools. The Security log reports lsass threads. Values are multiples of 4 from the same ID space as PIDs | Per host | VR-011 |
| Terminal session ID | Windows | 0 for services. 1 for the first console session. RDP sessions take the lowest free ID ≥ 1 (on servers, typically 2, 3, …) | Per host per boot | [VR-026](telemetry-sources.md#10-realism-verification-register) |
| logind session number | Linux (systemd) | Monotonic per boot. Prefixed `c` for some console sessions on some distributions | Per host per boot | VR-029 |
| Ephemeral source port | Windows, Linux | Windows: 49152–65535. Linux: 32768–60999, hash-based selection per destination (RFC 6056). Never reused while a flow is in TIME_WAIT for the same 4-tuple | Per host | VR-023 |
| DNS transaction ID | All | 16-bit, from the resolver's stream | Per query | — |
| Zeek `uid` | Zeek | `C` plus a base-62 encoding of 96 bits from the sensor stream (17–18 characters) | Per connection | [VR-032](telemetry-sources.md#10-realism-verification-register) |
| Community ID | Network sources that support it | Community ID v1, computed exactly from the 5-tuple with seed 0 (`1:<base64 SHA-1>`) | Per flow | [VR-033](telemetry-sources.md#10-realism-verification-register) (published test vectors) |
| `EventRecordID` | Windows channels | `InitialOffset + SinkSequence`. The offset is sampled from host age and channel verbosity | Per channel per host | VR-007 |
| CloudTrail `eventID`, `requestID` | AWS | `eventID`: UUID version 4. `requestID`: per-service format (UUID, or 16 upper-case alphanumeric characters for S3) | Per event and request | VR-038 |
| Entra `id`, `correlationId` | Entra ID | UUID version 4. `correlationId` is shared by the events of one sign-in flow | Per flow | VR-039 |
| Okta `uuid`, `transaction.id` | Okta | UUID version 4, and a 20–25 character transaction identifier | Per event and request | VR-040 |
| `Message-ID` | Email | `<{random}@{sending host FQDN}>` in the sending system's format | Per message | VR-044 |
| File hashes | All | Synthetic but consistent: `HMAC-SHA256(run-independent catalog key, catalogItem ‖ version ‖ platform ‖ relativePath)` produces the SHA-256. MD5, SHA-1, and IMPHASH are derived in the same way. The same binary build has the same hashes on every host and in every run ([synthetic data policy §6](synthetic-data-policy.md#6-credentials-and-secrets)) | Per software file build | — |

> **SHA-1 use.** Community ID v1 requires SHA-1. This is a non-security, interoperability
> use. The call site carries a justified suppression of CA5350. No other code may use SHA-1.

### 3.3 Stability rules

| Rule | Statement |
|---|---|
| ID-1 | Identical run inputs ([simulation engine §10](../architecture/04-simulation-engine.md#10-determinism-contract)) produce identical Veyra and native identifiers |
| ID-2 | Export format does not affect identifiers. JSONL, XML, CSV, and EVTX exports of one run carry the same `EventRecordID`s, GUIDs, and PIDs |
| ID-3 | Native identifiers of world entities (SIDs, GUIDs, MACs) depend only on the world generation inputs, not on the simulation window or scenarios |
| ID-4 | A scenario added to an existing run specification does not change the native identifiers of world entities. It may change runtime identifiers (PIDs, LUIDs, ports) from the point where its actions first interact with shared state |
| ID-5 | No identifier is stable across a change of `GeneratorEpoch` |

### 3.4 Cross-run alignment

Run comparison (module M11) aligns records from two runs by `(SinkName, CausalPath,
observation ordinal within the action, record ordinal within the observation)`. Behaviors
draw from path-keyed random streams. A change to one person's profile therefore leaves
everyone else's `CausalPath`s and records alignable, even though `RecordId`s shift.

---

## 4. Correlation dimensions

### 4.1 Time

Every record carries three times. Provenance keeps all three. Native records keep only the
first, as the source writes it.

| Time | Meaning | Where it lives |
|---|---|---|
| Recorded time | `truncate(hostClock(t_obs + δ_gen), precision)` | Native timestamp field |
| Observation time | True time at which the effect happened | Provenance |
| Write time | `t_obs + δ_gen + δ_write`, which orders the sink | Provenance, and the sink order |

Correlation consequences:

- Two hosts' records of one network flow differ by the hosts' clock offsets plus jitter.
  Validators recompute every recorded time **exactly** from provenance and the clock model.
  This is not tolerance-based.
- Observable pivots across hosts use time windows sized from the sensor profiles: the
  maximum plausible offset plus the maximum latency. Windows are declared per pivot rule (§6).
- Time-zone rendering follows the source: Windows event XML in UTC, IIS W3C logs in UTC,
  Apache/Nginx in local time with an offset, traditional syslog in local time without a
  year or offset, RFC 3339 syslog with an offset, Zeek in Unix epoch seconds, and cloud
  logs in UTC ([telemetry sources](telemetry-sources.md)).

### 4.2 Identity and name representation

One account appears in many forms. Each source field uses exactly one form.

| Source and field | Form | Example |
|---|---|---|
| Windows event `System/Computer` | Host DNS name as configured | `HV-WS-0142.corp.harborview.internal` |
| 4624/4625 `TargetUserName`, `TargetDomainName` | SAM name, NetBIOS domain | `john.smith`, `HARBORVIEW` |
| 4624 interactive `SubjectUserName` | Computer account (the logon runs as SYSTEM, `SubjectLogonId` `0x3e7`) | `HV-WS-0142$` |
| 4624/4625 network logon `Subject*` | Null SID, `-`, `-`, `0x0` | `S-1-0-0` |
| 4624/4625 `WorkstationName` | NetBIOS name **claimed by the client** (blank or arbitrary for non-Windows or attacker tools) | `HV-WS-0142` |
| 4624/4625 `IpAddress` | Plain IPv4, IPv6, or `-` for local logons | `10.20.4.31` |
| 4768 `TargetUserName`, `TargetDomainName` | SAM name, Kerberos realm (upper case) | `john.smith`, `CORP.HARBORVIEW.INTERNAL` |
| 4769 `TargetUserName` | `user@REALM` | `john.smith@CORP.HARBORVIEW.INTERNAL` |
| 4769 `ServiceName` | Service account SAM name | `HV-WS-0142$`, `svc-sql` |
| 4768/4769/4771 `IpAddress` | IPv4-mapped IPv6 | `::ffff:10.20.4.31` |
| 4776 `TargetUserName`, `Workstation` | SAM name, client-claimed NetBIOS name | `john.smith`, `HV-WS-0142` |
| Sysmon `User` | `DOMAIN\user`, or `NT AUTHORITY\SYSTEM` | `HARBORVIEW\john.smith` |
| PowerShell 4103 `ContextInfo` user | `DOMAIN\user` | `HARBORVIEW\john.smith` |
| Linux syslog `HOSTNAME` | Short hostname | `hv-web01` |
| Linux auth messages | Local user name | `deploy` |
| Proxy user (authenticated) | Depends on the authentication scheme: Negotiate/Kerberos `user@REALM`, NTLM `DOMAIN\user`, Basic as typed | [VR-034](telemetry-sources.md#10-realism-verification-register) |
| DNS query names | Lower case, FQDN without the trailing dot in most sources. Zeek keeps the case as queried | `fs01.corp.harborview.internal` |
| Entra and Okta | UPN or login | `john.smith@harborview.example` |
| CloudTrail `userIdentity` | Type-specific (`IAMUser` name, `AssumedRole` ARN with session name) | `arn:aws:sts::111122223333:assumed-role/Admin/john.smith` |

Rendering goes through `PrincipalNameFormatter.Format(PrincipalRef, PrincipalNameForm,
SimInstant)`. The time parameter matters: after a rename, records show the name valid
**at that moment**. Sensors never build principal strings themselves.

### 4.3 Logon sessions (Windows)

A `LogonSession` links:

```
DC:   4768 (TGT) ─┐            4769 (service ticket, LogonGuid G)
                  │                │
Host: 4648? ──► 4624 (TargetLogonId L, LogonGuid G, TargetLinkedLogonId L′ if split token)
                  ├─ 4672 (SubjectLogonId L, when privileged)
                  ├─ 4688 / Sysmon 1 (LogonId L / SubjectLogonId L) for every process in the session
                  ├─ 4800/4801 lock and unlock, 4778/4779 RDP reconnect and disconnect
                  └─ 4647 (user-initiated logoff) ─► 4634 (TargetLogonId L)
```

- A split token (UAC, administrator) produces two 4624 events with the same timestamp
  second and mutual `TargetLinkedLogonId`s. Elevated processes carry the elevated LUID.
- Network logons (type 3) for SMB, LDAP, and RPC are short-lived. Their 4634 may come
  seconds to minutes later, or when the SMB session idles out.
- A Kerberos client requests a service ticket for a given SPN at most once per ticket
  lifetime per logon session, unless the cache is purged or the session ends (COR-016).

### 4.4 Processes and process trees

- Each `ProcessInstance` has one identity: host, boot, PID, start time, and (with Sysmon) a
  `ProcessGuid`. Every record about the process (4688, 4689, Sysmon 1/3/5/7/10/11/22,
  PowerShell 4103/4104, EDR records, and file-system evidence attribution) renders from
  that instance.
- **Parent fields come from the parent instance at the child's start time.** If the parent
  has already exited, Sysmon `ParentProcessGuid`, `ParentProcessId`, and `ParentImage`
  still name it. A later process may reuse that PID. 4688 `ProcessId` (the creator) is the
  raw PID.
- **Lineage rules** are content (`platform-profiles/process-lineage`), keyed by OS build. A
  process can only start under a parent that the lineage catalog allows for its launch
  mechanism. Examples:

| Launch mechanism | Parent → child (Windows 11 / Server 2022+) |
|---|---|
| Interactive shell start | `winlogon.exe` → `userinit.exe` → `explorer.exe`. `userinit.exe` exits |
| Service start | `services.exe` → `svchost.exe -k <group> -p [-s <service>]` or the service image |
| Scheduled task | `svchost.exe -k netsvcs -p -s Schedule` → task action image, or `taskhostw.exe` for COM handler tasks |
| WMI provider host | `svchost.exe -k DcomLaunch -p` → `WmiPrvSE.exe` |
| PowerShell remoting | `svchost.exe -k DcomLaunch -p` → `wsmprovhost.exe -Embedding` |
| Console application | Console host `conhost.exe 0xffffffff -ForceV1` started **as a child of** the console application |
| User starts a program from the Start menu | `explorer.exe` → program |

Lineage entries are tracked under [VR-025](telemetry-sources.md#10-realism-verification-register).
Sources: manifest of a reference install, public documentation, and corpora.

### 4.5 Remote sessions

**RDP** (Windows): firewall or NAT decision → `TerminalServices-RemoteConnectionManager`
1149 → 4624 type 3 (NLA through CredSSP) → 4624 type 10 (`LogonProcessName` `User32`) →
`LocalSessionManager` 21 (logon) and 22 (shell start) → 24 (disconnect) / 25 (reconnect) /
4778 / 4779 → 23 (logoff) → 4634/4647. A failed NLA authentication produces 4625 with
logon type **3**, not 10. Session ID, user, and source address must agree across all of these
([VR-004, VR-026](telemetry-sources.md#10-realism-verification-register)).

**SSH** (Linux): `sshd[P]: Accepted <method> for <user> from <ip> port <p> ssh2` →
`sshd[P]: pam_unix(sshd:session): session opened for user <user>(uid=…)` →
`systemd-logind[L]: New session <n> of user <user>.` → processes in the session → `sshd[P]:
pam_unix(sshd:session): session closed …` → `systemd-logind[L]: Session <n> logged out.`
Process name `P` is `sshd` on OpenSSH before 9.8 and `sshd-session` from 9.8 onward. The
distribution's OpenSSH version decides ([VR-028](telemetry-sources.md#10-realism-verification-register)).

**VPN**: the VPN gateway authentication record (and RADIUS/NPS 6272/6273 where modeled)
assigns a pool address. Every later flow from that address until disconnect belongs to that
user, and internal sensors see the pool address.

### 4.6 Network flows

- A flow exists once in `NetworkModel` as `(protocol, src ip:port, dst ip:port, start, end,
  bytes and packets each way)`, plus its NAT translations per filtering device.
- Each sensor on the routed path renders the flow in **its** address space:

| Sensor position | Sees |
|---|---|
| Initiating host (Sysmon 3, Windows Filtering Platform 5156) | Internal source, pre-NAT destination |
| Internal network monitor (Zeek on a span port) | Internal addresses |
| Edge firewall, outbound (pfSense `filterlog` on the LAN interface) | Internal source (filtering happens before outbound NAT) |
| Edge firewall, inbound port forward | External source, **internal** destination after translation ([VR-035](telemetry-sources.md#10-realism-verification-register)) |
| External server (web access log, cloud audit) | Post-NAT public source address |
| Proxy-mediated HTTP | The client↔proxy flow and the proxy↔server flow are separate flows. The server sees the proxy's egress address. Correlate them by time and URL |

- Byte counts agree across sensors within the protocol overhead that each sensor counts.
  Zeek `orig_bytes` counts payload. `orig_ip_bytes` includes IP headers.
- Flows to a closed port produce a reset (TCP) or ICMP unreachable (UDP, when not
  filtered). They never produce application records.

### 4.7 DNS

Resolution precedes use. A connection to a name-based destination requires a resolution on
the initiating host within the cached TTL. The connected address must be one of the
answers. The client resolver cache suppresses server queries within the TTL (COR-051).
Applications with their own resolvers bypass the OS cache **and** the DNS client telemetry
(for example Sysmon 22) where the real application does
([VR-015](telemetry-sources.md#10-realism-verification-register)).

### 4.8 Web and proxy

One user-visible page load is an `HttpTransaction` tree: the main document plus subresources
from the site's catalog entry, each with its own request line, status, size, content type,
referrer, and user agent consistent with the browser build. Proxies log `CONNECT
host:443` for HTTPS unless TLS inspection is enabled. With inspection, they log full URLs.
Web servers that Veyra simulates log the same transactions with their own clock and the
client address they see.

### 4.9 Directory and administrative changes

Every simulated directory change is a `WorldChange` **and** produces the matching audit
records: 4720 create, 4722 enable, 4724 reset, 4725 disable, 4726 delete, 4738 change,
4728/4732/4756 add to a global, local, or universal group, 4729/4733/4757 remove, 4740
lockout, 4767 unlock. All of them are logged on the DC that performed the change. Evidence
exports of the directory (LDIF-style object dumps) show the accumulated state at
acquisition: `whenCreated`, `whenChanged`, `pwdLastSet`, `memberOf`, `lastLogonTimestamp`
(with its replication lag, [VR-012](telemetry-sources.md#10-realism-verification-register)),
and `badPwdCount`.

### 4.10 Files, hashes, and evidence

- Telemetry about a file (Sysmon 11/23/26, 4663 when object auditing is on, EDR file events)
  and evidence about the file (file-system timeline, document metadata) render from the
  same `FileObject` history. Timestamps agree within source precision and the host clock.
- Hashes of a software build are identical everywhere they appear: Sysmon 1 and 7, AV and
  EDR detections, and evidence listings.
- Shell histories (PSReadLine `ConsoleHost_history.txt`, `.bash_history`) contain exactly
  the interactive commands that the simulated user typed, in order. Commands executed
  through scripts or remoting do not appear in interactive histories, matching the
  real tools' semantics ([VR-043](telemetry-sources.md#10-realism-verification-register)).

### 4.11 Cloud and SaaS (Phase 4)

Sign-in flows link IdP records (Entra `correlationId`, Okta `transaction.id`, and
`authenticationContext.externalSessionId`) with service-provider audit records (Microsoft
365 unified audit, CloudTrail with `sessionCredentialFromConsole` and federated
`AssumeRoleWithSAML`), through the session runtime. Delivery delays follow source profiles
(CloudTrail typically delivers within minutes, [VR-038](telemetry-sources.md#10-realism-verification-register)).

### 4.12 Email (Phase 3)

A message has one `Message-ID`, one set of headers, and one delivery path. Gateway, MTA, and
mailbox evidence (`Received` chains, message trace, and the mailbox item) agree on it. Links
and attachments in mail correlate with proxy transactions and file creations when the
simulated user clicks or opens them.

### 4.13 Worked example: exposed RDP password spray (Phase 1 scenario)

| # | Record (sink) | Correlating fields |
|---|---|---|
| 1 | Edge firewall pass, inbound TCP to the RDP port forward (`fw-edge-01/filterlog`) | External source `198.51.100.23:51234`, internal destination `10.20.1.15:3389` |
| 2 | 4625 ×N, logon type 3, `LogonProcessName` `NtLmSsp ` (with its trailing space), `AuthenticationPackageName` `NTLM`, sub-status `0xC000006A` for existing users and `0xC0000064` for unknown names (`HV-RDS-01/Security`) | `IpAddress` `198.51.100.23`. `WorkstationName` as the attacking tool claims |
| 3 | 4776 ×N, status matching row 2 (`HV-DC-01/Security`) | `TargetUserName`. `Workstation` matches row 2's `WorkstationName` |
| 4 | 4740 when an account crosses the lockout threshold (PDC emulator), then 4625 `0xC0000234` | `TargetUserName`, `CallerComputerName` ([VR-008](telemetry-sources.md#10-realism-verification-register)) |
| 5 | Success: 4776 `0x0`, 4624 type 3 then type 10 with source `198.51.100.23` and LUID L, `LocalSessionManager` 21/22 with session ID S, `RemoteConnectionManager` 1149 | LUID L, session ID S, source address |
| 6 | Discovery: Sysmon 1 and 4688 for `whoami.exe /all`, `net.exe group "Domain Admins" /domain`, `nltest.exe /dclist:` | `LogonId` L. `ParentImage` is the shell in session S |
| 7 | 4661/4662 or LDAP-related records on the DC (when the sensor profile audits them) | Source address of `HV-RDS-01` |

The scenario's answer key references these records by native coordinates (`Computer`,
channel, `EventRecordID`) and by `RecordId` ([scenario DSL](scenario-dsl.md)).

---

## 5. Invariants

**Severity.** *Error* fails release validation and blocks a run from being marked
*Valid*. *Warning* is reported. Phase gives the phase in which the invariant becomes
mandatory. Diagnostics use VY5000–VY5999 (the code equals 5000 + the COR number).

| ID | Invariant | Severity | Phase |
|---|---|---|---|
| COR-001 | Every record has a provenance chain to an action, and every action to an activity with an actor | Error | 1 |
| COR-002 | Every recorded timestamp equals the value re-derived from observation time, generation latency, the host clock model, and source precision | Error | 1 |
| COR-003 | Within a sink, write order is non-decreasing in write time. Recorded timestamps are non-decreasing except where the host clock stepped backwards (a time-change record exists) or the source's ordering semantics allow disorder | Error | 1 |
| COR-004 | Effects never precede causes: observation time ≥ start of the causing action ≥ scheduling time of its activity | Error | 1 |
| COR-010 | Principal names, SIDs, and domains in records match the directory state **at the record's observation time**, in the field's representation form (§4.2) | Error | 1 |
| COR-011 | SIDs are well formed. Well-known SIDs and RIDs are used correctly (`S-1-5-18`, `-500`, `-512`, `S-1-5-32-544`, and so on) | Error | 1 |
| COR-012 | A LUID referenced by a record exists on that host and boot, and the record falls inside the session's lifetime. Logoff records come last | Error | 1 |
| COR-013 | Kerberos logons: the 4624 `LogonGuid` equals the 4769 `LogonGuid` of the service ticket used. NTLM and local logons have the all-zero GUID | Error | 1 |
| COR-014 | Split-token logons produce paired 4624 records with mutual `TargetLinkedLogonId`s. Elevated processes use the elevated LUID | Error | 1 |
| COR-015 | Logon failures carry the status and sub-status of the actual failure branch. Lockout state matches the directory's policy and counters | Error | 1 |
| COR-016 | A service ticket for a given SPN is requested at most once per ticket lifetime per logon session, unless the cache was purged or the ticket expired | Warning | 1 |
| COR-020 | Every process start has a parent that was alive at the child's start, or a baseline process with a historical start time. Parent fields equal the parent's own identity | Error | 1 |
| COR-021 | PIDs are unique among live processes on a host. Windows PIDs are multiples of 4 | Error | 1 |
| COR-022 | Process exit follows start, with the same identity. Activity attributed to a process falls between its start and exit | Error | 1 |
| COR-023 | Parent → child pairs are permitted by the lineage catalog for the host's OS build and the launch mechanism | Error | 1 |
| COR-024 | Image metadata (`OriginalFileName`, company, product, version, hashes) matches the software catalog entry for the installed build on that host | Error | 1 |
| COR-025 | A process's user, integrity level, and token elevation match its logon session and launch mechanism | Error | 1 |
| COR-030 | RDP session records follow the sequence in §4.5, with consistent session ID, user, and source address | Error | 1 |
| COR-031 | SSH session records follow the sequence in §4.5, with consistent PID, user, source address, and logind session | Error | 2 |
| COR-040 | Every flow seen by a sensor exists in the network model, is routable, and the sensor lies on its path | Error | 1 |
| COR-041 | Each sensor sees the flow in its own address space (pre- or post-NAT, per §4.6). NAT translations are consistent for the life of the flow | Error | 1 |
| COR-042 | Firewall decisions equal the rule-set evaluation at the flow's time, including logging flags | Error | 1 |
| COR-043 | Byte and packet counts agree across sensors within each sensor's counting semantics | Warning | 2 |
| COR-044 | Flows to closed or filtered ports have no application-layer records | Error | 1 |
| COR-050 | A connection to a name-based destination is preceded by a resolution on that host within the TTL, and the address is among the answers | Error | 1 |
| COR-051 | The client and server caches suppress repeat queries within the TTL. Negative answers are cached per SOA minimum | Warning | 1 |
| COR-052 | Names that do not exist in the DNS model resolve to NXDOMAIN. Only the synthetic Internet registry answers external names | Error | 1 |
| COR-060 | Proxied transactions appear in the proxy log with the client address and authenticated user, and in the server log (when simulated) with the proxy egress address. Status codes and sizes agree | Error | 2 |
| COR-070 | Every account-management record corresponds to exactly one world change, and vice versa for sensors that audit that change | Error | 1 |
| COR-071 | Directory evidence at acquisition equals the snapshot plus all applied changes, including replication-lagged attributes | Error | 3 |
| COR-080 | File evidence timestamps agree with file telemetry within source precision and host clock offset | Error | 3 |
| COR-081 | Scheduled-task evidence (task XML) agrees with 4698/4702 and TaskScheduler operational records | Error | 3 |
| COR-082 | Shell histories contain exactly the interactive commands of the simulated user, in order | Error | 3 |
| COR-090 | Every scenario expectation and answer-key reference resolves to existing records or evidence | Error | 1 |
| COR-091 | Every record labeled `Malicious` traces to a scenario step. Every `BenignSuspicious` record traces to a benign behavior | Error | 1 |
| COR-092 | Learner-facing exports contain no labels, Veyra internal identifiers, or provenance fields | Error | 1 |

---

## 6. Observable correlation and pivots

A **pivot rule** declares that an analyst can join records of two sources on a key derived
only from native fields, within a time window. Pivot rules are code, defined next to each
source schema (`ISourceSchema.Pivots`), and documented in
[telemetry sources](telemetry-sources.md).

| Pivot (examples, Phase 1) | Key | Window | Expectation |
|---|---|---|---|
| Security 4624 → 4688 / Sysmon 1 | (`Computer`, LUID), split at boot boundaries | Session lifetime | Complete |
| Sysmon 1 → Sysmon 3, 11, 22 | (`Computer`, `ProcessGuid`) | Process lifetime | Complete |
| Sysmon 3 → firewall log | Community ID, or the 5-tuple in the firewall's address space | ± maximum host offset + 2 s | Complete when the firewall is on the path |
| Firewall inbound → 4625/4624 | (source address, destination host) | ± maximum host offset + 5 s | Complete |
| 4624 (Kerberos) → DC 4769 | `LogonGuid` | ± 10 min | Complete |
| Sysmon 22 → DNS server log | (client address, query name) | ± maximum host offset + 2 s | Best effort (caches) |
| Proxy log → server access log | (URL, time), proxy egress address | ± offsets + 5 s | Complete for simulated servers |

**Requirements.** For every *Complete* pivot, the validator computes the joins that the
observable key produces and compares them with ground truth. Recall must be 1.0 and
precision ≥ 0.999. The only acceptable false joins are real-world ambiguities that a source
exhibits, such as PID reuse inside a window, and each is listed in the pivot's
documentation. *Best effort* pivots are reported with their measured recall and precision.

---

## 7. Contracts

```csharp
namespace Veyra.Core.Correlation;

/// <summary>Kinds of keys that join records across sources.</summary>
public enum CorrelationKeyKind
{
    /// <summary>A host, by native name.</summary>
    Host,

    /// <summary>A principal, by SID or native name.</summary>
    Account,

    /// <summary>A logon session (host, boot segment, LUID).</summary>
    LogonSession,

    /// <summary>A process instance.</summary>
    Process,

    /// <summary>An RDP, SSH, or VPN session.</summary>
    RemoteSession,

    /// <summary>A network flow.</summary>
    NetworkFlow,

    /// <summary>A DNS query and its answer.</summary>
    DnsTransaction,

    /// <summary>An HTTP request and response.</summary>
    HttpTransaction,

    /// <summary>A file on a host.</summary>
    File,

    /// <summary>A file hash value.</summary>
    FileHash,

    /// <summary>An email message.</summary>
    EmailMessage,

    /// <summary>A cloud sign-in or console session.</summary>
    CloudSession,

    /// <summary>A cloud API request.</summary>
    CloudRequest,
}

/// <summary>A normalized join key derived only from native record fields.</summary>
/// <param name="Kind">The kind of entity the key identifies.</param>
/// <param name="Scope">Disambiguating scope, for example the host name for a LUID.</param>
/// <param name="Value">Normalized value, for example "0x2a7f31c".</param>
public readonly record struct ObservableKey(CorrelationKeyKind Kind, string Scope, string Value);

/// <summary>Extracts observable keys from the records of one source.</summary>
public interface IObservableKeyExtractor
{
    /// <summary>The source whose records this extractor reads.</summary>
    SourceId Source { get; }

    /// <summary>Adds the keys present in <paramref name="record"/> to <paramref name="keys"/>.</summary>
    void Extract(in SequencedRecord record, ICollection<ObservableKey> keys);
}

/// <summary>How completely a pivot must reproduce ground truth.</summary>
public enum PivotExpectation
{
    /// <summary>Recall 1.0 and precision ≥ 0.999 against ground truth.</summary>
    Complete,

    /// <summary>Measured and reported; no threshold.</summary>
    BestEffort,
}

/// <summary>A declared analyst pivot between two sources.</summary>
public sealed record PivotRule(
    string Id,
    SourceId From,
    SourceId To,
    CorrelationKeyKind Key,
    TimeSpan WindowBefore,
    TimeSpan WindowAfter,
    PivotExpectation Expectation);

/// <summary>Formats principals in the representation a source field requires.</summary>
public interface IPrincipalNameFormatter
{
    /// <summary>Formats <paramref name="principal"/> as of <paramref name="at"/>.</summary>
    string Format(PrincipalRef principal, PrincipalNameForm form, SimInstant at);
}

/// <summary>Principal representations used by native sources (§4.2).</summary>
public enum PrincipalNameForm
{
    /// <summary>SAM account name, for example "john.smith" or "HV-WS-0142$".</summary>
    SamAccountName,

    /// <summary>NetBIOS domain name, for example "HARBORVIEW".</summary>
    NetBiosDomain,

    /// <summary>"DOMAIN\user".</summary>
    DownLevelLogonName,

    /// <summary>Kerberos realm in upper case.</summary>
    KerberosRealm,

    /// <summary>"user@REALM".</summary>
    KerberosPrincipal,

    /// <summary>User principal name.</summary>
    UserPrincipalName,

    /// <summary>SID string.</summary>
    Sid,
}
```

```csharp
namespace Veyra.Core.Correlation.Validation;

/// <summary>Checks one correlation invariant over a run's records and provenance, in streaming fashion.</summary>
public interface ICorrelationValidator
{
    /// <summary>Invariant identifier, for example "COR-013".</summary>
    string InvariantId { get; }

    /// <summary>Observes one record with its provenance. Called in canonical order.</summary>
    void Observe(in SequencedRecord record, in RecordProvenance provenance);

    /// <summary>Finishes validation and reports violations.</summary>
    void Complete(IDiagnosticSink diagnostics);
}
```

`Diagnostic` values from validators carry the invariant ID, up to 20 example `RecordId`s,
the simulated time, and a ground-truth explanation. Explanations appear only in instructor
and developer reports.

---

## 8. Validation process

1. Application runs the validators in a pipeline stage that reads the canonical dataset and
   provenance in canonical order. Validators are independent and run in parallel. Each
   validator's own logic is sequential.
2. A run's validation result is written to `validation/correlation.json`, a summary with
   counts per invariant, and to `validation/pivots.json`, the measured recall and precision
   per pivot ([export and run layout](export-and-run-layout.md)).
3. CI runs the full validator set on golden runs for every supported blueprint and scenario
   ([testing](../architecture/09-testing-and-validation.md)).
4. A *Warning* that persists for a release is reviewed by AG-19 and either fixed or
   documented as a known limitation.

---

## 9. Acceptance tests

| ID | Test |
|---|---|
| EC-AT-01 | A Phase 1 golden run (small-business, 7 days, RDP spray) passes every Phase 1 invariant with zero errors |
| EC-AT-02 | Mutation tests: for each invariant, a test corrupts one record (for example, changes one LUID or shifts one timestamp by 1 ms) and the validator reports exactly that violation |
| EC-AT-03 | Every *Complete* pivot reaches recall 1.0 and precision ≥ 0.999 on the golden runs |
| EC-AT-04 | Name representation: a table-driven test renders one principal in every form in §4.2 and compares with expected strings, including after a rename |
| EC-AT-05 | Native identifier allocators pass property tests: uniqueness among live objects, Windows PID multiples of 4, Linux wrap-around, LUID monotonicity per boot, RID pool behavior |
| EC-AT-06 | Community ID matches the specification's published test vectors |
| EC-AT-07 | Cross-run alignment: changing one person's behavior parameter keeps ≥ 99% of other people's records alignable by `CausalPath` |
| EC-AT-08 | Learner exports contain no `veyra`-internal identifiers, labels, or provenance fields (scanner over all learner-facing outputs) |

## 10. Ownership

| Area | Owner | Consumers |
|---|---|---|
| Invariant catalog (§5), validator framework, `ObservableKey`, `PivotRule` contracts | AG-04 | AG-12 (validation stage), AG-16 (workbench pivots), AG-19 |
| Windows allocators, Windows representation rules, Windows pivots | AG-05 | AG-04, AG-18 |
| Linux and network allocators, rules, pivots | AG-06 | AG-04 |
| Cloud identifiers, rules, pivots | AG-07 | AG-04 |
| Validation reports and regression tracking | AG-19 | All |

A new invariant, pivot, or identifier format is a contract change
([agent ownership §5](../architecture/10-agent-ownership.md#5-contract-change-process)).
