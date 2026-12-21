# Domain Model Specification

| | |
|---|---|
| Status | Proposed |
| Deliverable | 3. Domain model specification |
| Owners | AG-03 World and Environment (entities, generation), AG-02 Foundations (primitives) |
| Code home | `Veyra.Core.Primitives`, `Veyra.Core.World`, `Veyra.Core.Environment`, `Veyra.Core.Definitions` |

The domain model describes the simulated organization **as it exists**: who works there,
which accounts and machines they use, how the network is laid out, which data exists,
how the organization changed over time, and which sensors can see what. The simulation
engine ([04](04-simulation-engine.md)) animates this model. It does not redefine it.

---

## 1. Modeling conventions

| Convention | Rule |
|---|---|
| Identifiers | Every entity has a strongly typed, dense ID: `readonly record struct XxxId(uint Value)`. IDs are assigned in deterministic generation order and are **world-scoped**. They are never shown in learner-facing artifacts. Artifacts use realistic native identifiers: SIDs, GUIDs, hostnames, UPNs. |
| Native identifiers | SIDs, object GUIDs, machine GUIDs, MAC addresses, and cloud object IDs are generated once at world creation from dedicated random streams and stored on the entity. They never change unless a world change says so. |
| Immutability | Definitions and the `WorldSnapshot` are immutable. Only `WorldState` mutates, only on the engine thread, and only through `WorldChange` values (§5). |
| Time | `SimInstant` (UTC, 100 ns ticks) for instants. `DateOnly` and `TimeOnly` for local calendar values, always paired with a `TimeZoneId`. `TimeSpan` for durations. `DateTime` and `DateTimeOffset` appear only at formatting boundaries. |
| Text | Ordinal comparison everywhere (`StringComparer.Ordinal`/`OrdinalIgnoreCase`). Display casing follows the native system's rules (for example, NetBIOS names upper case). |
| Collections | `ImmutableArray<T>` in snapshots. Dictionaries are never enumerated to produce output. Output order always comes from explicit sort keys. |
| Serialization | Core types carry **no** serialization attributes. Content DTOs (Veyra.Content) and output DTOs (Veyra.Exporters) map to and from Core types ([ADR-0010](../adr/0010-json-source-generation.md)). |
| Network values | `IpAddress` and `IpNetwork` are Core structs (IPv4 stored as `uint`, IPv6 as `UInt128`). They give exact control over canonical formatting (RFC 5952) and IPv4-mapped forms (`::ffff:10.20.4.31`), which several Windows events use. `MacAddress` is likewise a Core struct. |

### 1.1 Identifier catalog

| ID type | Display form (diagnostics and instructor views only) | Scope |
|---|---|---|
| `SiteId` | `site-0003` | World |
| `DepartmentId` | `dept-0012` | World |
| `PersonId` | `person-000042` | World |
| `DirectoryId` | `dir-0001` | World (AD domain, Entra tenant, Okta org, a host's local SAM, a host's Linux local accounts, an AWS account) |
| `AccountId` | `acct-000137` | World (unique across directories) |
| `GroupId` | `grp-000210` | World |
| `HostId` | `host-000318` | World |
| `NetworkSegmentId`, `SubnetId` | `seg-0004`, `net-0011` | World |
| `ServiceId`, `ApplicationId`, `TenantId` | `svc-0021`, `app-0007`, `ten-0002` | World |
| `ShareId`, `DocumentId`, `MailboxId` | `share-0005`, `doc-0012345`, `mbx-000042` | World |
| `SensorId`, `SinkId` | `sensor-00031`, `sink-00057` | World |
| `ExternalPartyId` | `ext-0009` | World |
| `WorldChangeId` | `chg-00001234` | Run |
| `ActivityId`, `ActionId`, `ObservationId` | `act-…`, `acn-…`, `obs-…` (64-bit sequence) | Run ([04 §6](04-simulation-engine.md#6-actions-observations-and-causality)) |
| `RecordId` | `r-<sink:6 hex>-<seq:10 hex>` | Run ([event correlation §3](../specifications/event-correlation.md#3-identifiers)) |

```csharp
namespace Veyra.Core.Primitives;

/// <summary>A dense, world-scoped identifier assigned in deterministic generation order.</summary>
public interface IEntityId<TSelf> : IEquatable<TSelf>, IComparable<TSelf>
    where TSelf : struct, IEntityId<TSelf>
{
    /// <summary>Zero-based ordinal within the entity kind.</summary>
    uint Value { get; }

    /// <summary>Stable lowercase prefix used in diagnostics, for example "host".</summary>
    static abstract string Prefix { get; }
}

/// <summary>Identifies a simulated host.</summary>
public readonly record struct HostId(uint Value) : IEntityId<HostId>
{
    /// <inheritdoc />
    public static string Prefix => "host";

    /// <inheritdoc />
    public int CompareTo(HostId other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"host-{Value:D6}");
}
```

---

## 2. Aggregate overview

```mermaid
classDiagram
    direction LR
    class Organization
    class Site
    class Department
    class Person
    class IdentityDirectory
    class Account
    class Group
    class Entitlement
    class Host
    class NetworkModel
    class ServiceEndpoint
    class BusinessApplication
    class CloudTenant
    class FileShare
    class DocumentDescriptor
    class Mailbox
    class SensorDeployment
    class BehaviorAssignment
    class OrganizationKnowledge
    class WorldChange
    class Misconfiguration
    class ExternalWorld

    Organization "1" --> "*" Site
    Organization "1" --> "*" Department
    Department "1" --> "*" Person : members
    Person "1" --> "*" Account : owns
    IdentityDirectory "1" --> "*" Account
    IdentityDirectory "1" --> "*" Group
    Group "*" --> "*" Account : members
    Account "*" --> "*" Entitlement
    Site "1" --> "*" Host
    Host "*" --> "1" NetworkModel : attached via interfaces
    Host "1" --> "*" ServiceEndpoint
    BusinessApplication "*" --> "*" ServiceEndpoint
    CloudTenant "1" --> "*" Account
    Host "1" --> "*" FileShare
    FileShare "1" --> "*" DocumentDescriptor
    Account "1" --> "0..1" Mailbox
    Host "1" --> "*" SensorDeployment
    Person "1" --> "1" BehaviorAssignment
    Organization "1" --> "1" OrganizationKnowledge
    Organization "1" --> "*" WorldChange : history
    Organization "1" --> "*" Misconfiguration
    Organization "1" --> "1" ExternalWorld
```

---

## 3. Entities

The tables list each entity's **required** attributes. Generators may add attributes only
through a contract change ([agent ownership §5](10-agent-ownership.md#5-contract-change-process)).

### 3.1 Organization and structure

**Organization**

| Attribute | Type | Notes |
|---|---|---|
| `Name`, `LegalName` | string | Fictional. Generated by a name grammar per industry ([content packs §6](../specifications/content-packs.md#6-datasets)) |
| `Industry` | enum `IndustryKind` | SmallBusiness, Education, Healthcare, Legal, Manufacturing, Saas, ManagedServiceProvider, Enterprise, Other |
| `SizeBand` | enum | Micro (≤ 25), Small (≤ 100), Medium (≤ 1,000), Large (≤ 5,000) |
| `PublicDnsDomain` | DnsName | Under a reserved suffix ([synthetic data policy §3](../specifications/synthetic-data-policy.md#3-reserved-namespaces)), for example `harborview-dental.example` |
| `InternalDnsDomain` | DnsName | Under `.internal`, for example `corp.harborview.internal` |
| `NetBiosDomainName` | string ≤ 15 | Upper case, for example `HARBORVIEW` |
| `FoundedOn` | DateOnly | Drives how deep the history goes (§5) |
| `HeadquartersSiteId` | SiteId | |
| `Locale` | string | `en-US` in Phases 1–4 |

**Site**: `SiteId`, `Name`, `Kind` (Headquarters, Branch, Clinic, Campus, Plant,
DataCenter, Cloud), `TimeZoneId`, `CountryCode`, `City` (real city names allowed), fictional
street address, `BusinessCalendarId`, `OpenedOn`.

**Department**: `DepartmentId`, `Name`, `Code`, `Function` (Executive, Finance, HumanResources,
InformationTechnology, Sales, Marketing, Operations, Legal, Clinical, Teaching, Engineering,
Production, Support, Facilities), `ParentDepartmentId?`, `HeadPersonId?`, `SiteIds`,
`CostCenter`.

### 3.2 People

**Person**

| Attribute | Type | Notes |
|---|---|---|
| `GivenName`, `FamilyName`, `PreferredName?` | string | From frequency-weighted, provenance-tracked datasets |
| `DisplayName` | string | Follows the organization's convention (for example "Family, Given" in some law firms) |
| `EmploymentType` | enum | Employee, Contractor, Intern, Vendor, Volunteer, Student (school blueprint only) |
| `JobTitle`, `Seniority` | string, enum | From an industry × department title catalog |
| `DepartmentId`, `ManagerId?`, `SiteId` | IDs | Manager hierarchy is acyclic (DM-INV-010) |
| `WorkArrangement` | enum | Onsite, Hybrid, Remote, Shift |
| `HireDate`, `TerminationDate?` | DateOnly | |
| `Traits` | `PersonaTraits` | Normalized 0–1 values sampled at generation: `TechnicalSkill`, `SecurityAwareness`, `PasswordHygiene`, `Punctuality`, `AfterHoursPropensity`, `TravelPropensity`. Behaviors read them. Scenarios may select on them |
| `Phone` | string | Fictional numbering ranges only |

### 3.3 Identity

**IdentityDirectory**

| Attribute | Type | Notes |
|---|---|---|
| `Kind` | enum `DirectoryKind` | ActiveDirectoryDomain, EntraTenant, OktaOrganization, GoogleWorkspace, AwsAccount, WindowsLocalSam (per host), LinuxLocal (per host) |
| `DnsName`, `NetBiosName?`, `KerberosRealm?` | | The AD realm is the DNS name in upper case |
| `DomainSid?` | Sid | `S-1-5-21-x-y-z`. Sub-authorities come from the directory's random stream |
| `FunctionalLevel?` | enum | AD forest and domain functional level |
| `PasswordPolicy` | record | Minimum length, complexity, history, maximum age, lockout threshold, lockout duration, observation window |
| `KerberosPolicy?` | record | Maximum user ticket lifetime (default 10 h), renewal lifetime (default 7 d), maximum clock skew (default 5 min) |
| `Synchronization?` | record | For example AD → Entra through Entra Connect with a 30-minute cycle, password hash sync on or off |
| `DomainControllers` | HostId[] | Includes the PDC emulator role holder, which handles lockout and bad-password counting |

**Account**

| Attribute | Type | Notes |
|---|---|---|
| `DirectoryId`, `Kind` | | User, Computer, Service, GroupManagedService, BuiltIn, Krbtgt, Guest, CloudUser, CloudGuest (B2B), IamUser, IamRole, LinuxUser, LinuxSystem |
| `OwnerPersonId?` | PersonId | Null for service, built-in, and shared accounts. Shared accounts set `IsShared` |
| `SamAccountName`, `UserPrincipalName?`, `DisplayName` | | Naming conventions follow the directory's **naming eras** (§5.2) |
| `Sid?`, `ObjectGuid?`, `CloudObjectId?` | | RIDs increase with creation time within a domain (DM-INV-002) |
| `Enabled`, `Created`, `PasswordLastSet`, `AccountExpires?` | | |
| `Password` | `PasswordState` | `Strength` (KnownWeak, Weak, Moderate, Strong), `PatternFamily` (for example SeasonYear), `Compromised` (bool, set only by scenarios). **Veyra stores no password text** except in answer keys for scenarios that require it ([synthetic data policy §6](../specifications/synthetic-data-policy.md#6-credentials-and-secrets)) |
| `UserAccountControl` | flags | Native AD semantics: DONT_EXPIRE_PASSWORD, TRUSTED_FOR_DELEGATION, DONT_REQ_PREAUTH, and others |
| `ServicePrincipalNames` | string[] | For example `MSSQLSvc/sql01.corp.harborview.internal:1433` |
| `SupportedEncryptionTypes?` | flags | `msDS-SupportedEncryptionTypes`. It drives the 4768/4769 `TicketEncryptionType` |
| `MfaMethods` | enum[] | Cloud and SSO directories |
| `LastLogonTimestamp?` | SimInstant | Replicated, so it updates only when older than 14 days minus a random 0–5 days ([telemetry sources VR-012](../specifications/telemetry-sources.md#10-realism-verification-register)) |
| `AdminTier?` | enum | Tier0, Tier1, Tier2 when the blueprint models tiered administration |
| `LinkedAccountIds` | AccountId[] | For example `jsmith` linked to `jsmith-adm` |

**Group**: `DirectoryId`, `Name`, `Scope` (DomainLocal, Global, Universal, BuiltinLocal,
HostLocal, Cloud), `Category` (Security, Distribution), `Sid?`, `WellKnown?` (DomainAdmins RID
512, DomainUsers 513, DomainComputers 515, DomainControllers 516, SchemaAdmins 518,
EnterpriseAdmins 519, Administrators S-1-5-32-544, Users S-1-5-32-545, RemoteDesktopUsers
S-1-5-32-555, and others), `Description`.

**GroupMembership**: `GroupId`, `Member` (`PrincipalRef` = account or group), `AddedAt`,
`AddedBy?`. Nesting is allowed and acyclic (DM-INV-006).

**Entitlement**: a discriminated set:

| Kind | Meaning |
|---|---|
| `LocalAdministrator` | A principal in a host's local Administrators group |
| `UserRight` | A Windows user-rights assignment (for example SeRemoteInteractiveLogonRight) per host or GPO scope |
| `ShareAccess` | Share and NTFS permissions (simplified ACE list: principal, rights, inheritance) |
| `ApplicationRole` | A role in a business application or SaaS tenant |
| `CloudPolicy` | A simplified IAM policy statement set (effect, actions, resources) |
| `Delegation` | AD Kerberos delegation (Unconstrained, Constrained, ResourceBased) or OU delegation |
| `SudoRule` | A Linux sudoers rule (who, hosts, run-as, commands, NOPASSWD) |

### 3.4 Hosts

**Host**

| Attribute | Type | Notes |
|---|---|---|
| `Hostname`, `Fqdn` | | NetBIOS-compatible (≤ 15 characters) for Windows |
| `Kind` | enum | Workstation, Laptop, VirtualDesktop, Kiosk, Server, DomainController, NetworkAppliance, Printer, MedicalDevice, IndustrialHmi, MobileDevice (later) |
| `Roles` | tags | FileServer, WebServer, DatabaseServer, RemoteDesktopHost, JumpHost, BackupServer, ManagementServer, BuildAgent, and others |
| `OperatingSystem` | `OsInstall` | `OsSpecId` (for example `windows-11-24h2`), `Build` (for example `26100.4652`, from a dated catalog), `Edition`, `InstalledOn`, `PatchLevelDate` |
| `SiteId`, `Interfaces` | | Each interface has a MAC (catalog vendor OUI plus random suffix, or locally administered for VMs), a subnet, and an addressing mode (Static or DHCP) |
| `DomainMembership?` | | Directory plus computer `AccountId` |
| `MachineSid?`, `MachineGuid` | | `MachineGuid` seeds host-specific GUID formats such as the Sysmon ProcessGuid prefix |
| `Hardware` | | Model (catalog), CPU cores, memory. Memory affects Windows service-host splitting |
| `PrimaryUserId?` | PersonId | |
| `InstalledSoftware` | `InstalledSoftware[]` | Catalog item, version, install path, install time. Versions are valid at install time (DM-INV-008) |
| `Services` | `HostServiceDefinition[]` | Windows services and systemd units with start type, account, and image path |
| `LocalAccounts`, `LocalGroups` | | Per-host directory (LocalSam or LinuxLocal) |
| `ClockModel` | | Base offset, drift (ppm), and synchronization source ([04 §3.4](04-simulation-engine.md#34-host-clocks-skew-and-jitter)) |
| `Lifecycle` | | Provisioned, reimaged, decommissioned, and the naming era it was created in |
| `Sensors` | SensorId[] | Deployments on this host (§3.8) |

### 3.5 Network

```mermaid
flowchart LR
    inet((Synthetic Internet)) --- edge[Edge firewall / NAT<br/>public 203.0.113.0/28]
    edge --- dmz[DMZ 10.20.250.0/24]
    edge --- core[Core switch / router]
    core --- srv[Servers 10.20.1.0/24]
    core --- usr[Users 10.20.4.0/22]
    core --- mgmt[Management 10.20.254.0/24]
    core --- guest[Guest Wi-Fi 10.20.200.0/22<br/>internet only]
    edge --- vpn[VPN pool 10.20.240.0/24]
    usr -. "HTTP(S) via proxy" .-> proxy[Proxy 10.20.1.20:3128] --> edge
```

| Element | Required attributes |
|---|---|
| `AddressPlan` | Per-site IPv4 supernets from RFC 1918 and an optional IPv6 ULA prefix. External addresses come only from the synthetic Internet registry ([synthetic data policy §3](../specifications/synthetic-data-policy.md#3-reserved-namespaces)) |
| `NetworkSegment` | Purpose (Users, Servers, Dmz, Management, Guest, Voice, Ot, Medical, Vpn, Cloud), VLAN ID, trust level |
| `Subnet` | CIDR, gateway, DHCP scope (range, lease time), DNS servers, segment |
| `FilteringDevice` | Interfaces, rule set (ordered: action, source, destination, service, log flag), NAT rules (egress PAT, inbound port forwards), which sensors it hosts |
| `Proxy` | Listener, authentication mode, TLS inspection on or off, categorization catalog |
| `DnsInfrastructure` | Internal zones (AD-integrated), forwarders, external resolvers, client resolver configuration, WPAD/PAC presence |
| `RemoteAccess` | VPN gateway, pool, authentication method (RADIUS/NPS, SAML), split tunnel on or off |
| `RoutingPolicy` | Inter-segment reachability and which filtering devices sit on each path. The engine uses it to decide which network sensors see a flow |

### 3.6 Services, applications, and tenants

- **ServiceEndpoint**: host, protocol, port, service kind (Ldap, Kerberos, Smb, Rdp, Ssh,
  Http, Https, Dns, Sql, Smtp, Imap, Winrm, Rpc, Ntp, Syslog), TLS on or off, exposure
  (Internal, Dmz, Internet through a NAT rule).
- **BusinessApplication**: a fictional name from the knowledge graph, kind (Erp, Ehr, Lms,
  Sis, Dms, Crm, Ticketing, Payroll, Hris, SourceControl, CiCd, Rmm), hosting (OnPremises
  host, SaaS tenant), base URL, authentication (Kerberos, Ntlm, Forms, Saml through an
  identity provider, OIDC), and access groups.
- **CloudTenant**: kind (EntraId, Microsoft365, Aws, GoogleWorkspace, Okta), tenant or
  account identifiers (synthetic, in platform-correct formats), regions, enabled audit
  sources, and licensing that controls which audit fields exist.

### 3.7 Data and communications

- **FileShare**: host, share name, local path, purpose, folder taxonomy (from blueprint
  templates), share and NTFS permissions.
- **DocumentDescriptor**: path, owner, created/modified/accessed times, size, MIME type,
  template ID, classification label, content seed. The evidence generator renders content
  lazily ([module specifications M04](../specifications/module-specifications.md#m04-forensic-evidence-generator)).
- **Mailbox** and **MailDomain**: mailbox per account, folders, MX hosts, SPF, DKIM, and
  DMARC records, all synthetic.

### 3.8 Sensors

**SensorDeployment**

| Attribute | Notes |
|---|---|
| `SourceId` | For example `windows.security`, `windows.sysmon`, `linux.auth`, `dns.zeek`, `proxy.squid`, `firewall.pfsense`, `web.iis`, `cloud.aws.cloudtrail` ([telemetry sources §1](../specifications/telemetry-sources.md#1-source-catalog)) |
| `Placement` | Host (`HostId`), network path (`FilteringDeviceId` plus interface), or tenant (`TenantId`) |
| `ProfileId` | Sensor profile from content: audit policy, Sysmon configuration, logging level, field options |
| `Sinks` | One or more `SinkId`s (channel or log file) |
| `Collection` | LocalOnly, or forwarded (agent kind, forwarding delay distribution, outage windows) |
| `Retention` | Maximum local log size and rotation policy (affects host-local evidence only) |
| `ActiveFrom`, `ActiveTo?` | Deployment window. Visibility gaps are realistic and intentional |

### 3.9 Schedules and behavior assignment

- **BusinessCalendar**: working days, holiday rules (fixed, nth weekday, Easter-relative,
  observed-on-weekend shifts), site opening hours.
- **ShiftPattern**: for healthcare and manufacturing, for example 07:00–19:00 / 19:00–07:00
  rotations or three 8-hour shifts.
- **MaintenanceWindow**: for example "second Tuesday of the month + 2 days, 22:00–02:00
  local" for patching. Also backup windows and scan windows.
- **BehaviorAssignment**: `PersonId` (or automation actor) → `BehaviorProfileId` plus
  sampled parameters ([04 §5](04-simulation-engine.md#5-actors-behaviors-and-activities)).

### 3.10 Organization knowledge graph

`OrganizationKnowledge` makes content coherent across artifacts. Documents, email,
tickets, file names, and chat all refer to the **same** projects, vendors, clients, and
systems:

| Node | Examples of use |
|---|---|
| `Project` (code name, owner, members, dates) | Folder names, meeting invites, email threads, document titles |
| `Vendor` (fictional name, service, contacts at `.example` domains, invoice cadence) | Invoices, vendor-portal browsing, phishing pretexts |
| `ClientOrMatter` (law firm), `Patient` (healthcare, synthetic only), `Course` (education), `Customer` and `Product` (SaaS) | Domain-specific documents and application data |
| `InternalSystem` (internal name and the application it refers to) | Help-desk tickets, IT documentation |
| `TicketSequence` | Realistic ticket numbers (for example `INC0012345`) that increase over time |

### 3.11 External world

`ExternalWorld` holds everything outside the organization. All of it is synthetic:

- **ExternalParty**: partners, customers, internet scanners, cloud providers' service
  identities, and adversaries. Each has a kind, infrastructure, and a behavior profile.
- **ExternalHost**: addresses from the synthetic Internet registry, an autonomous system
  number from the documentation ranges (AS64496–64511, AS65536–65551), and geolocation
  (real countries and cities are allowed for sign-in geolocation realism).
- **InternetCatalog**: benign destinations, platform-intrinsic service endpoints (for example
  OS update and cloud identity endpoints), and categorization, governed by the
  [synthetic data policy §4](../specifications/synthetic-data-policy.md#4-real-world-references).

### 3.12 Misconfigurations

**Misconfiguration** is ground truth for defensive-review exercises: `Kind` (catalog ID such
as `ad.kerberoastable-service-account`, `net.rdp-exposed-to-internet`,
`host.shared-local-admin-password`, `identity.stale-account-not-disabled`,
`cloud.storage-public-read`), `Targets`, `Severity`, `IntroducedAt`, `Evidence`
(where it shows: AD attribute, configuration file path, firewall rule ID, audit-log event).

---

## 4. Runtime state

Runtime state exists only while the engine runs. It is mutable and owned by
`Veyra.Core.Simulation`. The world snapshot never contains it.

| Runtime object | Contents | Native semantics modeled |
|---|---|---|
| `HostRuntime` | Boot session (`BootId`, boot time), clock offset, process table, logon sessions, DNS client cache, ephemeral port allocator, open flows, mapped drives, console lock state | Windows PIDs are multiples of 4, reused after exit. Linux PIDs increase up to `pid_max` and wrap. LUIDs increase within a boot session. Windows ephemeral ports 49152–65535, Linux 32768–60999 |
| `ProcessInstance` | PID, image, command line, current directory, start time, parent reference, user and logon session, integrity level, terminal session, token elevation, exit time and code | Parent processes may exit before their children. A child's recorded parent PID can then refer to a reused PID, as on real systems |
| `LogonSession` | LUID, logon GUID, logon type, account, authentication package, source address and port, linked LUID (split token), elevated flag, terminal session, start and end | |
| `KerberosTicketCache` | TGT and service tickets per logon session, with lifetimes and renewals | TGT 10 h by default, renewals up to 7 d |
| `DomainControllerRuntime` | Bad-password counts, lockout state, PDC emulator forwarding | Lockout threshold, duration, and observation window from the directory policy |
| `DnsResolverRuntime` | Client and server caches with TTL countdown, negative caching | A cache hit produces no server-side query |
| `NatTable`, `FirewallConnectionTable` | Translations and connection state per filtering device | |
| `CloudSessionRuntime` | Sign-in sessions, refresh tokens, MFA-remembered devices, AssumeRole sessions | |

---

## 5. History and change

### 5.1 World changes

All change to persistent world state is expressed as `WorldChange` values. This applies
both to the synthesized **pre-history** (before T0) and to changes **during** the
simulation:

```csharp
namespace Veyra.Core.World;

/// <summary>A dated, attributed change to persistent world state.</summary>
public abstract record WorldChange
{
    /// <summary>Run-scoped sequence identifier.</summary>
    public required WorldChangeId Id { get; init; }

    /// <summary>True time at which the change took effect.</summary>
    public required SimInstant At { get; init; }

    /// <summary>Who made the change (an account, an automation actor, or the system).</summary>
    public required ChangeActor Actor { get; init; }

    /// <summary>Whether the change was synthesized history or produced by a simulated action.</summary>
    public required WorldChangeOrigin Origin { get; init; }
}

/// <summary>A new account was provisioned.</summary>
public sealed record AccountCreated(AccountId Account) : WorldChange;

/// <summary>An account was enabled or disabled.</summary>
public sealed record AccountEnabledChanged(AccountId Account, bool Enabled) : WorldChange;

/// <summary>An account password was changed by the user or reset by an administrator.</summary>
public sealed record PasswordChanged(AccountId Account, PasswordState NewState, bool AdministrativeReset) : WorldChange;

/// <summary>A principal was added to or removed from a group.</summary>
public sealed record GroupMembershipChanged(GroupId Group, PrincipalRef Member, MembershipChangeKind Kind) : WorldChange;

// Also: PersonHired, PersonTerminated, PersonTransferred, HostProvisioned, HostReimaged,
// HostDecommissioned, SoftwareInstalled, SoftwareUpdated, ServiceConfigured,
// SensorConfigurationChanged, PolicyChanged, NetworkRuleChanged, MisconfigurationIntroduced,
// MisconfigurationRemediated.
```

During simulation, a world change is applied by the action handler that causes it. It
therefore also yields observations, for example `AccountManagementObserved` (4720/4722/4738
on a domain controller). Pre-history changes yield **metadata only**: `whenCreated`,
`pwdLastSet`, membership dates, install dates, document timestamps, and ticket history.
They never produce telemetry records.

### 5.2 Organizational history synthesis

Pre-history spans from `FoundedOn` (capped at 15 years) to T0. It is generated by
`HistorySynthesizer` so that today's world looks like it grew there:

| Phenomenon | Effect visible in artifacts |
|---|---|
| Hires and terminations from a tenure distribution | RIDs ordered by hire date. Disabled former-employee accounts. Some former employees never disabled (misconfiguration, by probability) |
| Naming eras (convention changes) | Older hosts named `DESKTOP-7H2KQ9P`, newer `HV-WS-0142`. Older accounts `jsmith`, newer `john.smith` |
| Hardware refresh cycles (3–5 years) | OS builds and install dates spread realistically, with some legacy systems |
| Migrations (for example to Entra ID or Exchange Online) | Hybrid remnants: synced accounts, stale on-premises objects, documentation describing the project |
| Administrative turnover | Previous administrators' accounts, scripts with their initials, old scheduled tasks |
| Password policy changes | `pwdLastSet` clusters around policy-change dates |
| Incidents and audits (benign) | Tickets and documents referencing past events |

---

## 6. Domain invariants

The world generator validates these after generation. The engine re-checks those marked
**R** after every world change in debug builds and in a sampled fraction in release builds.

| ID | Invariant |
|---|---|
| DM-INV-001 | Hostnames are unique per DNS domain. Windows hostnames are ≤ 15 characters and use only valid NetBIOS characters |
| DM-INV-002 | SIDs are unique. Domain RIDs for non-built-in principals are ≥ 1000 and increase with creation time within each domain controller's RID pool (pools of 500 by default, gaps allowed, [event correlation §3.2](../specifications/event-correlation.md#32-native-identifier-allocation)) **R** |
| DM-INV-003 | Every enabled interactive user account has exactly one owner, or is flagged `IsShared` or as a service account **R** |
| DM-INV-004 | An IP address is assigned to at most one interface per routing domain at any instant. DHCP leases fall inside the scope and lease times **R** |
| DM-INV-005 | `HireDate` < `TerminationDate`. Accounts are created at most 14 days before hire. After termination, accounts are disabled within the deprovisioning policy, unless the misconfiguration `identity.stale-account-not-disabled` targets the account **R** |
| DM-INV-006 | Group nesting is acyclic **R** |
| DM-INV-007 | A host's OS build was released on or before its `PatchLevelDate`, and that date is ≤ the current simulated time **R** |
| DM-INV-008 | Every installed software version was released on or before its install time ([content packs §7](../specifications/content-packs.md#7-catalogs-with-temporal-validity)) |
| DM-INV-009 | External addresses come only from the synthetic registry. Internal addresses come only from RFC 1918 or ULA space |
| DM-INV-010 | Manager hierarchies are acyclic. Department heads belong to their department |
| DM-INV-011 | Every Kerberos-authenticating service account with an SPN has a consistent `SupportedEncryptionTypes` and password state |
| DM-INV-012 | Every sensor's placement can observe what its profile claims (for example, a perimeter firewall sensor sits on at least one path to the Internet) |

---

## 7. Environment generation (module M03)

### 7.1 Stages

`IWorldGenerator` builds a `WorldSnapshot` from a compiled `EnvironmentBlueprint`,
parameters, and a seed. Each stage reads earlier stages' output and draws from its own random
stream (`env/<stage>`). This keeps stages independent: changing stage 10's logic does not
alter stage 4's people.

| # | Stage | Output |
|---|---|---|
| 1 | Organization profile | Organization, domains, size band |
| 2 | Sites and calendars | Sites, time zones, business calendars, shift patterns |
| 3 | Structure | Departments, positions with spans of control, title assignments |
| 4 | People | Names (locale-weighted), tenure and hire dates, managers, traits |
| 5 | Directories and accounts | AD domain with SID, built-ins, OU design, users per naming era, admin and service accounts, computer accounts, cloud directories and synchronization |
| 6 | Groups and entitlements | Role and department groups, application access, nesting, local admin rights, share ACLs, sudo rules, cloud policies |
| 7 | Network | Address plan, segments, DHCP, DNS, NAT, proxy, VPN, rules |
| 8 | Hosts | Workstations (1:1, shared, kiosks), servers implied by required services, OS and builds by refresh cycle, naming eras, hardware |
| 9 | Services and applications | Endpoints bound to hosts, business applications, tenants |
| 10 | Software | Role and department software sets with versions valid at install time |
| 11 | Data | Shares, folder taxonomies, document descriptors, mailboxes |
| 12 | History | Pre-T0 `WorldChange` stream and derived metadata (§5.2) |
| 13 | Misconfigurations | Applied from blueprint probabilities and explicit selections, recorded as ground truth |
| 14 | Sensors | Deployments from the selected sensor posture profile |
| 15 | Validation | DM invariants, safety lint of generated names, generation report |

```csharp
namespace Veyra.Core.Environment;

/// <summary>Generates a complete, validated world from a compiled blueprint.</summary>
public interface IWorldGenerator
{
    /// <summary>
    /// Generates the world as it exists at <paramref name="request"/>.Epoch (T0 minus warm-up).
    /// Deterministic for identical requests and content.
    /// </summary>
    WorldGenerationResult Generate(WorldGenerationRequest request, IProgress<StageProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>Inputs to world generation.</summary>
public sealed record WorldGenerationRequest(
    EnvironmentBlueprint Blueprint,
    BlueprintParameters Parameters,
    ContentCatalog Content,
    RandomStreamKey Seed,
    SimInstant Epoch);

/// <summary>The generated world plus statistics and diagnostics.</summary>
public sealed record WorldGenerationResult(
    WorldSnapshot? World,
    WorldGenerationStatistics Statistics,
    ImmutableArray<Diagnostic> Diagnostics);
```

### 7.2 Blueprint catalog

Blueprints are content ([content packs §5](../specifications/content-packs.md#5-content-kinds)).
The built-in `veyra.core` pack ships the following blueprints across the phases in
[the roadmap](../roadmap/roadmap.md). Each row lists the features that **must** distinguish it.
If those features are missing, the blueprint is not done.

| Blueprint | Size (default) | Identity | Distinguishing features | Typical misconfigurations | Phase |
|---|---|---|---|---|---|
| `small-business` | 15–60 people, 1 site | On-premises AD, single DC, Microsoft 365 later | Owner-run IT or a part-time MSP, flat network, one file server, consumer-grade edge with port forwards | RDP exposed through a port forward, shared local admin password, Domain Users in local Administrators | 1 |
| `hybrid-ad-enterprise` | 500–2,000, 3–6 sites | AD multi-site plus Entra Connect | Tiered admin accounts, WSUS/SCCM-style patching, proxy with authentication, VPN, server VLANs | Kerberoastable service accounts, unconstrained delegation, stale computer objects | 2 |
| `law-firm` | 40–300, 2–4 offices | AD plus Microsoft 365 | Partners, associates, paralegals. Matter-centric DMS, billing time entries, strict client confidentiality groups, heavy email with external parties | Over-broad matter folder ACLs, mail forwarding rules | 3 |
| `school` | 300–3,000 (incl. students) | Google Workspace or Entra plus local AD | Staff and student populations with term calendars, shared lab computers, Chromebook-style browsing, SIS and LMS, filtered guest network | Students in staff groups, shared teacher credentials | 3 |
| `hospital` | 800–5,000, 24×7 | AD plus Entra | Shift patterns, shared clinical kiosks with fast user switching, an EHR, a medical device VLAN, badge-tap style frequent logons | Flat medical VLAN, generic kiosk accounts | 4 |
| `manufacturer` | 200–2,000, plants in multiple time zones | AD | Three-shift production, an OT-adjacent DMZ, engineering workstations, ERP and MES, vendor remote access | Vendor VPN without MFA, legacy Windows in the plant DMZ | 4 |
| `saas-startup` | 20–200, remote-first | Google Workspace or Entra plus Okta, AWS | macOS-heavy laptops (later), GitHub and CI, cloud-native production in AWS, few on-premises servers | Long-lived access keys, overly permissive IAM roles, public storage bucket | 4 |
| `managed-service-provider` | 30–150 staff plus 5–20 client tenants | MSP AD plus per-client directories | RMM agents across clients, technician accounts with cross-tenant access, ticketing | Shared technician accounts, RMM over-privilege (supply-chain scenario context) | 5 |
| `cloud-first` | 50–1,000 | Entra ID only, Intune-managed devices | No on-premises DC, SaaS everywhere, Conditional Access, Microsoft 365 audit as the primary telemetry | MFA exclusions, legacy authentication allowed | 4 |
