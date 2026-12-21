# Simulation Engine Design

| | |
|---|---|
| Status | Proposed |
| Deliverable | 4. Simulation engine design (the most important architectural responsibility) |
| Owners | AG-04 Simulation Engine (engine, scheduler, actions framework, behaviors), AG-02 Foundations (time, randomness, math) |
| Code home | `Veyra.Core.Simulation`, `.Behaviors`, `.Time`, `.Randomness`, `.Observations`, `.Telemetry` (framework), `.Evidence` (framework) |
| Decisions | [ADR-0005](../adr/0005-simulation-pipeline.md), [ADR-0006](../adr/0006-deterministic-generation.md), [ADR-0007](../adr/0007-embedded-time-zone-rules.md) |

---

## 1. Responsibilities

The engine animates a [world](03-domain-model.md) over a time window. It produces:

1. **Records**: source-native telemetry, in per-sink write order.
2. **Evidence**: point-in-time host, user, and service artifacts at acquisition time.
3. **Provenance**: the causal graph activity → action → observation → record.
4. **World changes**: dated, attributed changes to persistent state.

The engine does **not** format output, perform IO, manage threads, or know about export
formats, runs, or UI. Veyra.Application drives it through `ISimulationOutput` ports (§12).

### 1.1 Prime directive

> **Every record and every evidence artifact is the observable effect of a simulated
> action, and every action has a cause: a behavior, an automation, or a scenario step.**

No code path may produce telemetry without an action, and no API exists for emitting
free-form records. Volume comes from simulating more people, hosts, days, or verbose
sensors. Veyra never adds unrelated filler events.

---

## 2. Execution model: discrete-event simulation

### 2.1 Timeline phases

```
WarmUpStart ─────────── Start (T0) ───────────────────────────── End
   │  warm-up: state evolves,  │  window: records are written       │ stop: in-flight work
   │  records rendered but     │  and evidence accumulates          │ is discarded; sink
   │  discarded (sequences     │                                    │ buffers flush
   │  and caches advance)      │                                    │
```

- **Warm-up** (default 3 days, minimum 1 day). Without it, every machine "boots" at T0,
  nobody is logged in, caches are empty, and every log starts at record 1. During warm-up
  the engine runs normally and sensors render records, so sink sequence numbers, DNS
  caches, Kerberos tickets, and logon sessions are realistic at T0. The records are not
  written. Evidence stores **do** accumulate during warm-up.
- **Pre-existing state at warm-up start**: hosts are already running. Boot times are
  sampled after the most recent maintenance window. Baseline OS processes are instantiated
  with historical start times and emit no observations. Sinks start from an initial sequence
  offset derived from host age and sensor verbosity. A domain controller's Security log
  therefore begins at an `EventRecordID` in the millions, not at 1.
- **Window**: records whose **observation time** falls in `[Start, End)` are written.
  Records that a source delivers late, such as cloud audit batches, are still written after
  their delivery delay.
- **Stop**: the engine processes no work scheduled at or after `End`. Then sink buffers
  flush and evidence is snapshotted at the **acquisition time** (default `End`, or a time set
  by the scenario, such as "incident response image taken at …").

### 2.2 Scheduler

A single priority queue holds `ScheduledItem`s ordered by `ScheduleKey(Ticks, Sequence)`.
`Sequence` is a global counter assigned at scheduling time. It breaks ties
deterministically: work scheduled earlier runs first at equal timestamps.

```
initialize WorldState from WorldSnapshot (as of WarmUpStart)
seed queue:
    per site/actor time zone: DayStart(localDate(WarmUpStart)) at local midnight
    per automation and system behavior: first occurrence
    per scenario plan: step triggers and world modifications
loop:
    item ← queue.Dequeue()
    if item.Time ≥ End: break
    now ← item.Time
    every 4,096 items: check cancellation, report progress
    sinks.AdvanceWatermark(now)         -- flush records whose WriteTime ≤ now
    item.Execute(context)               -- runs behaviors or actions, emits observations,
                                        -- schedules follow-ups
finally:
    sinks.FlushAll(); evidence.Snapshot(acquisitionTime); output.Complete()
```

Planning is **lazy**. Each actor's day is planned at local midnight of that day
(`DayStart`), so the queue holds about one day of work. Queue size scales with actors, not
with the window length.

### 2.3 Inline micro-timelines

An action handler may emit observations up to **2 seconds** after `now`. An interactive
logon, for example, spans AS-REQ, TGS-REQ, session creation, and `userinit.exe` over a few
hundred milliseconds. Anything later than 2 seconds **MUST** be scheduled as a separate item.
Handlers **MUST NOT** mutate state that another actor could observe in a way that depends on
the order within the micro-timeline.

---

## 3. Time

### 3.1 Simulation instant

`SimInstant` wraps `long UtcTicks` (100 ns since 0001-01-01T00:00:00Z, the same unit as
`DateTime.Ticks`). 100 ns covers the finest native precision Veyra needs (Windows
`SystemTime` in event XML). Durations use `TimeSpan`.

### 3.2 Time zones

Operating-system time-zone data differs between machines and over time, so Core **never**
uses `TimeZoneInfo` (banned). Zones come from content
([ADR-0007](../adr/0007-embedded-time-zone-rules.md)):

```yaml
# content/packs/veyra.core/catalogs/time-zones.yaml (excerpt)
apiVersion: veyra/v1
kind: TimeZoneCatalog
spec:
  zones:
    - id: America/Chicago               # IANA identifier (used in Linux artifacts, cloud logs)
      windowsId: Central Standard Time  # used in Windows artifacts and registry
      displayName: "(UTC-06:00) Central Time (US & Canada)"
      rules:
        - validFrom: 2007-03-11         # rules are piecewise by date
          posix: CST6CDT,M3.2.0,M11.1.0
```

`TimeZoneRules` evaluates POSIX TZ strings (POSIX.1-2017 §8.3 `TZ` format, `Mm.w.d/time`
transitions). It supports a list of dated rule segments for historical changes inside the
pre-history range. Tests compare every catalog zone against NodaTime's embedded TZDB as an
oracle, for every transition from 2007 to 2040
([testing §4.2](09-testing-and-validation.md#42-unit-and-property-tests)).

**Local-time resolution.** Behaviors schedule in local wall-clock time. When a local time
is ambiguous or missing, these rules apply:

| Situation | Default policy (`LocalTimeResolution`) | Rationale |
|---|---|---|
| Gap (spring forward, for example 02:30 does not exist) | `ShiftForward` by the gap length (02:30 → 03:30) | Matches how people and most schedulers behave |
| Overlap (fall back, 01:30 occurs twice) | `Earlier` (first occurrence) | Deterministic. Content can opt into `Later` or `Both` for task schedulers that run twice |
| Scheduled task semantics | Per platform profile, for example Windows Task Scheduler versus cron | Platform-specific realism. [VR-031](../specifications/telemetry-sources.md#10-realism-verification-register) |

### 3.3 Business calendars and schedules

`BusinessCalendar` answers `IsWorkingDay(site, date)`, `Holiday(site, date)`, and opening
hours. Holiday rules are content (fixed date, nth weekday of month, last weekday, Easter
offset, observed-day shifting). Shift patterns and maintenance windows are also content
([domain model §3.9](03-domain-model.md#39-schedules-and-behavior-assignment)).

### 3.4 Host clocks, skew, and jitter

Each host has a `HostClock` that maps **true time** to **host time**:

```
hostTime(t) = t + offset(t)
offset(t)   = offsetAtLastSync + driftPpm × (t − lastSync) × 1e-6
```

| Parameter | Typical values (content: `platform-profiles`) |
|---|---|
| Drift | 5–50 ppm, sampled per host |
| Synchronization | Domain members follow the domain hierarchy (frequent polls, residual of a few ms). Standalone Windows polls its configured Internet time source on a long interval (value per OS build, [VR-030](../specifications/telemetry-sources.md#10-realism-verification-register)). Linux uses chrony or systemd-timesyncd. Network devices use NTP or none |
| Correction | Slew for small offsets. **Step** above the platform threshold, which emits a time-change observation (Security 4616 and Kernel-General 1 on Windows, `systemd-timesyncd`/`chronyd` messages on Linux) |
| Misconfiguration | `host.clock-not-synchronized`: offsets of minutes. Kerberos fails beyond the 5-minute skew limit (4771 failure code 0x25, `KRB_AP_ERR_SKEW`) |

Every record a host sensor writes uses **that host's** clock. Cloud services use a service
clock with sub-millisecond offset. Network appliances use their own clock. Cross-source
skew is therefore real and explainable, and the answer key records it.

**Recording semantics** (per sensor and record kind):

| Field | Computation |
|---|---|
| Native timestamp | `truncate(hostTime(t_obs + δ_gen), sourcePrecision)`. Truncate, never round, as native loggers do |
| Write time (ordering) | `t_obs + δ_gen + δ_write`, in true time |
| `δ_gen` | Generation latency: 0 to a few ms for kernel/ETW sources, larger for agents that poll |
| `δ_write` | Write or flush latency: µs to ms for local logs, minutes for cloud delivery batches |

Source precisions are specified in [telemetry sources](../specifications/telemetry-sources.md):
100 ns for Windows event `SystemTime`, ms for Sysmon `UtcTime`, s for traditional syslog,
µs for RFC 3339 syslog and Zeek, s for CloudTrail `eventTime`.

### 3.5 Latency and jitter models

All delays come from **named distributions** in platform and behavior profiles. Code never
uses constants. Examples: LAN round-trip time (lognormal, median 0.4 ms), WAN/Internet RTT
by distance class, DNS server processing time, HTTP server response time by content class,
process start-up latency, human think time, typing time for credentials.

---

## 4. Deterministic randomness

### 4.1 Stream derivation

There is no single global random sequence. Every consumer draws from a **named stream**
derived from a hierarchical key:

```
key(root)        = SHA-256( "veyra/rng/v1" ‖ 0x00 ‖ seed as UInt64 little-endian )
key(parent / s)  = SHA-256( key(parent) ‖ 0x01 ‖ UTF-8(s) )           -- string segment
key(parent / n)  = SHA-256( key(parent) ‖ 0x02 ‖ n as Int64 LE )      -- ordinal segment
state(key)       = the 32 digest bytes as four UInt64 LE words → xoshiro256** state
                   (an all-zero state is replaced by SplitMix64 expansion of the first word)
```

Consequences:

- Streams are **independent of execution order**. Adding an employee does not change any
  other employee's random draws. Shared-state interactions still couple them, for example
  PID allocation on a shared server.
- Consumers can open a stream for any path at any time without coordination.
- `xoshiro256**` and `SHA-256` are fully specified algorithms. SHA-256 is in the BCL.
  Golden test vectors pin both
  ([testing §4.2](09-testing-and-validation.md#42-unit-and-property-tests)).

**Stream path registry** (prefixes are reserved per owner. New prefixes require a contract
change):

| Prefix | Owner | Example |
|---|---|---|
| `env/<stage>` | AG-03 | `env/people`, `env/history` |
| `native-id/<kind>/<entity>` | AG-03 | `native-id/sid/dir-0001` |
| `behavior/<actor>/<yyyy-MM-dd>` | AG-04 | `behavior/person-000042/2026-03-03` |
| `activity/<activityKey>/<ordinal>` | AG-04 | Derived by the activity |
| `auto/<host>/<task>/<occurrence>` | AG-04 | `auto/host-000017/gpupdate/412` |
| `host/<host>/<allocator>` | AG-04 | `host/host-000318/pid` |
| `sensor/<sensor>` | AG-05..07 | Jitter and latency per sensor |
| `scenario/<scenarioInstance>/<part>` | AG-08 | `scenario/s01/bindings/targetUsers` |
| `content/<generator>/<entity>` | AG-18 | Document and email body generation |

### 4.2 `DeterministicRandom`

```csharp
namespace Veyra.Core.Randomness;

/// <summary>xoshiro256** generator whose state is derived from a <see cref="RandomStreamKey"/>.</summary>
public sealed class DeterministicRandom
{
    /// <summary>Opens the stream for <paramref name="key"/>. Equal keys always yield equal sequences.</summary>
    public static DeterministicRandom Open(RandomStreamKey key);

    /// <summary>The key this stream was opened with.</summary>
    public RandomStreamKey Key { get; }

    /// <summary>Next 64 uniformly distributed bits.</summary>
    public ulong NextUInt64();

    /// <summary>Uniform double in [0, 1) built from the top 53 bits.</summary>
    public double NextDouble();

    /// <summary>Unbiased integer in [minInclusive, maxExclusive) (Lemire's method).</summary>
    public int NextInt32(int minInclusive, int maxExclusive);

    /// <summary>Unbiased integer in [minInclusive, maxExclusive).</summary>
    public long NextInt64(long minInclusive, long maxExclusive);

    /// <summary>True with the given probability.</summary>
    public bool NextBoolean(double probabilityTrue);

    /// <summary>Fills <paramref name="destination"/> with random bytes.</summary>
    public void NextBytes(Span<byte> destination);

    /// <summary>A GUID with RFC 9562 version 4 and variant bits, for vendor fields that carry random GUIDs.</summary>
    public Guid NextGuidV4();

    /// <summary>Opens a child stream; does not advance this stream.</summary>
    public DeterministicRandom Fork(string segment);

    /// <summary>Opens a child stream by ordinal; does not advance this stream.</summary>
    public DeterministicRandom Fork(long ordinal);
}
```

### 4.3 `DeterministicMath`

`System.Math` transcendental functions delegate to platform C runtimes, whose results can
differ in the last unit of precision between Windows, Linux, and macOS, or between x64 and
arm64. A one-ulp difference can flip a rounded timestamp and break byte-identical output.
Core therefore provides `DeterministicMath.Log/Exp/Pow/Sin/Cos/Log1p/Expm1/LogGamma`. They
are implemented with range reduction and fixed minimax polynomials, using only IEEE 754
basic operations, which are correctly rounded and deterministic. The banned-API list makes
`System.Math.Log/Exp/Pow/Sin/Cos/…` a compile error in deterministic projects. `Math.Sqrt`,
`Floor`, `Ceiling`, `Round`, `Abs`, `Min`, and `Max` are exact and allowed.

Accuracy target: ≤ 2 ulp over the documented domain. The **deterministic** property is the
contract. Accuracy is a quality metric. Conversions from doubles to ticks or counts always
use `Math.Floor` or `Math.Round(x, MidpointRounding.ToEven)` explicitly.

### 4.4 Distributions

```csharp
namespace Veyra.Core.Randomness;

/// <summary>A sampling distribution over <typeparamref name="T"/>.</summary>
public interface IDistribution<out T>
{
    /// <summary>Draws one sample from <paramref name="random"/>.</summary>
    T Sample(DeterministicRandom random);
}
```

| Distribution | Algorithm (fixed) | Typical use |
|---|---|---|
| Uniform (continuous, integer) | Direct, Lemire | Jitter, choices |
| Normal / truncated normal | Marsaglia polar; rejection within bounds | Arrival times, durations around a target |
| Log-normal | `exp(normal)` | Session lengths, file sizes, response times |
| Exponential | Inversion | Inter-arrival gaps |
| Gamma | Marsaglia–Tsang | Workload shapes; building block |
| Beta | Two gammas | Proportions (for example, the share of a day spent in an application) |
| Poisson | Knuth (λ < 30), PTRS (λ ≥ 30) | Counts per interval |
| Negative binomial | Gamma–Poisson mixture | Over-dispersed counts (email per day) |
| Categorical | Vose alias table | Weighted catalogs |
| Zipf | Rejection-inversion (Hörmann–Derflinger) | Popularity of sites, applications, files |
| Empirical | Piecewise-linear CDF | Distributions measured from references |
| Mixture | Weighted components | Bimodal behavior (lunch, end of day) |
| Non-homogeneous Poisson process | Lewis–Shedler thinning over 15-minute intensity bins per weekday | Diurnal and weekly rhythms |

Content expresses distributions declaratively, and the content compiler turns them into
`IDistribution<T>`:

```yaml
arrivalLocal:      { dist: truncatedNormal, mean: "08:40", stddev: "00:12", min: "07:30", max: "10:30" }
sessionLength:     { dist: lognormal, median: PT45M, sigma: 0.6 }
emailsSentPerDay:  { dist: negativeBinomial, mean: 12, dispersion: 3 }
siteChoice:        { dist: zipf, exponent: 1.07, catalog: internet/office-worker }
```

---

## 5. Actors, behaviors, and activities

### 5.1 Actor kinds

| Kind | Examples | Planning |
|---|---|---|
| `Employee` | Accountant, nurse, attorney, developer, teacher, student | Daily plan from a behavior profile and persona traits |
| `Administrator` | Help-desk, system administrator, cloud administrator | Employee plan plus an administrative task model |
| `Automation` | Backups, monitoring agents, software deployment, vulnerability scanner, CI agents, RMM | Schedules (cron-like, maintenance windows), job-duration distributions |
| `System` | Group Policy refresh, Kerberos renewals, Windows Update, AV scans, DHCP renewals, computer-account password rotation, time synchronization, log rotation, `cron` jobs | Platform behavior profiles per OS |
| `External` | Customers hitting the website, partners, internet background scanning | Arrival processes and per-party behavior |
| `Adversary` | Scenario-defined threat actor or insider | Scenario timeline only (§9) |

### 5.2 Behavior profiles and behavior code

Behavior **code** (`IActorBehavior`) implements the planning mechanics once. Behavior
**profiles** (content) parameterize it per role, industry, and organization. Authors tune
realism without code:

```yaml
apiVersion: veyra/v1
kind: BehaviorProfile
metadata: { id: veyra.core/office-worker-hybrid }
spec:
  base: employee
  presence:
    workingDayAttendance: 0.94             # PTO and sick days modeled separately
    remoteProbabilityByWeekday: { mon: 0.5, tue: 0.2, wed: 0.2, thu: 0.3, fri: 0.7 }
  day:
    arrivalLocal:  { dist: truncatedNormal, mean: "08:40", stddev: "00:15", min: "07:15", max: "10:30" }
    workDuration:  { dist: truncatedNormal, mean: PT8H20M, stddev: PT35M, min: PT6H, max: PT11H }
    lunch:         { probability: 0.8, startLocal: { dist: normal, mean: "12:10", stddev: "00:25" }, duration: { dist: lognormal, median: PT35M, sigma: 0.3 } }
    screenLockIdle: PT10M                  # follows the GPO
  applications:                             # catalog references with Zipf-weighted daily usage
    catalog: software/office-productivity
    launchesPerHour: { dist: poisson, lambda: 1.6 }
  web:
    sessionsPerHour: { dist: poisson, lambda: 1.1 }
    catalog: internet/office-worker
    pagesPerSession: { dist: lognormal, median: 4, sigma: 0.7 }
  email:
    readsPerDay: { dist: negativeBinomial, mean: 45, dispersion: 4 }
    sendsPerDay: { dist: negativeBinomial, mean: 11, dispersion: 3 }
  files:
    shareAccessesPerDay: { dist: poisson, lambda: 9 }
  errors:
    passwordTypoProbability: 0.03          # per credential entry
    wrongShareProbability: 0.01
  afterHours:
    probability: { traitScaled: afterHoursPropensity, min: 0.01, max: 0.25 }
```

### 5.3 Daily planning algorithm (employee)

For each person at local midnight:

1. **Presence**: working day? (calendar, shifts, PTO and sickness processes, travel). Onsite
   or remote (profile × weekday × trait)? A remote day changes the network path (VPN or
   cloud-direct) and the time zone if the person is travelling.
2. **Anchor times**: arrival, lunch, and departure from the profile distributions. Truncated
   normals are clamped to opening hours.
3. **Session plan**: unlock or logon at arrival (logon if the machine rebooted overnight,
   otherwise unlock), with lock and unlock around breaks and idle periods. Logoff or a
   locked overnight session per the persona's habits.
4. **Workload streams**: application launches, browsing sessions, email reads and sends,
   share access, meetings (calendar-driven traffic), and printing. Each is a
   non-homogeneous Poisson stream over the presence intervals, weighted by the diurnal
   profile.
5. **Errors**: password typos at credential entry, mistyped server names (NXDOMAIN),
   access-denied on shares, application crashes (WER).
6. **After hours**: optional short sessions (VPN plus email check), scaled by trait.

The planner schedules `Activity` items. Activities expand into actions when they run, so
the plan stays small and state-aware.

### 5.4 Automation and system behaviors

These produce the steady background that real environments have. They are modeled
explicitly, never as noise:

| Behavior | Observable effects (examples) |
|---|---|
| Group Policy background refresh (every 90 min plus a random 0–30 min offset on members; 5 min on DCs) | LDAP and SMB to a DC, network logons (4624 type 3, 4634) on the DC, SYSVOL access |
| Kerberos ticket renewal and service tickets | 4769/4770 on DCs over the day |
| Computer account password rotation (30 days by default) | Machine account changes on DCs |
| Windows Update and Defender signature updates | Svchost and update-agent DNS and HTTPS to platform-intrinsic endpoints, process activity |
| Backups (nightly) | Bulk reads on file servers, backup-agent processes, network flows to the backup target |
| Vulnerability scanning (weekly) | Port sweeps (firewall and IDS logs), authentication attempts with a scanner account, many short connections |
| `cron` and systemd timers (Linux) | `pam_unix(cron:session)` session open and close pairs, `CRON[pid]` lines |
| DHCP lease renewals | DHCP server logs (Phase 3+), ARP and DNS dynamic updates |

### 5.5 Administrative behavior

Administrators follow the employee plan, plus a task model drawn from a weighted catalog:
account lifecycle (create, disable, reset password, unlock), group changes, server
maintenance over RDP or PowerShell remoting, software deployment, firewall rule changes,
and cloud console sessions. Administrative work produces **world changes**, so the
directory and the logs agree.

### 5.6 Noise and false positives (benign by construction)

"Noise" is benign activity that **looks** suspicious. It is generated by real behaviors and
labeled `BenignSuspicious` in provenance:

| Generator | What a learner sees |
|---|---|
| Stale credentials after a password change (a phone, a mapped drive, a service) | Repeated 4625/4771 from one device and lockouts (4740) |
| Administrators using built-in tools | `net.exe`, `whoami /all`, PowerShell remoting, encoded commands in management scripts |
| Vulnerability scanner | Port sweeps and failed logons from an internal scanner host |
| Developers and build agents | Compilers spawning many processes, script engines, downloads from package registries |
| Backup software | Mass file reads that resemble staging |
| Travel and VPN egress | Sign-ins from distant locations that look like impossible travel |
| Security product alerts on benign activity | EDR-style alerts on administrative scripts |

The density of benign-suspicious behavior is a run parameter (`noise: low | realistic | high`).
It never adds records without a behavior behind them.

---

## 6. Actions, observations, and causality

### 6.1 Contracts

```csharp
namespace Veyra.Core.Simulation;

/// <summary>Base type for all action requests. Concrete requests live in Platforms.* namespaces.</summary>
public abstract record ActionRequest
{
    /// <summary>Stable action kind, for example "windows.logon.interactive".</summary>
    public abstract ActionKind Kind { get; }
}

/// <summary>Encodes how a real system behaves when an action occurs.</summary>
public interface IActionHandler<in TRequest>
    where TRequest : ActionRequest
{
    /// <summary>Validates preconditions, mutates runtime and world state, emits observations, and schedules follow-ups.</summary>
    ActionOutcome Handle(TRequest request, ActionContext context);
}

/// <summary>Explicit handler registration. No reflection or assembly scanning.</summary>
public sealed class ActionRegistry
{
    /// <summary>Registers the single handler for <typeparamref name="TRequest"/>.</summary>
    public void Register<TRequest>(IActionHandler<TRequest> handler) where TRequest : ActionRequest;
}

/// <summary>Execution context of one action.</summary>
public sealed class ActionContext
{
    /// <summary>True time at which the action starts.</summary>
    public SimInstant Now { get; }

    /// <summary>Run-scoped identifier of this action.</summary>
    public ActionId Id { get; }

    /// <summary>Causal context inherited from the activity or parent action.</summary>
    public CausalContext Cause { get; }

    /// <summary>Mutable world state (engine thread only).</summary>
    public WorldState World { get; }

    /// <summary>Random stream derived from the causal stream key and this action's ordinal.</summary>
    public DeterministicRandom Random { get; }

    /// <summary>Emits an observation at <paramref name="at"/> (default: Now); at most 2 s after Now.</summary>
    public void Emit(Observation observation, SimInstant? at = null);

    /// <summary>Applies a persistent world change attributed to this action.</summary>
    public void Apply(WorldChange change);

    /// <summary>Runs a child action synchronously at Now and returns its outcome.</summary>
    public ActionOutcome Invoke(ActionRequest request);

    /// <summary>Schedules a child action after <paramref name="delay"/>, inheriting causality.</summary>
    public void Schedule(TimeSpan delay, ActionRequest request);
}
```

### 6.2 Causal context and labels

```csharp
namespace Veyra.Core.Simulation;

/// <summary>Why something happened. Propagates from activities to actions to observations.</summary>
public sealed record CausalContext(
    ActivityId Activity,
    ActorRef Actor,
    ActionId? ParentAction,
    ScenarioStepRef? ScenarioStep,
    CausalLabel Label,
    RandomStreamKey StreamKey);

/// <summary>Ground-truth label. Never written into learner-visible records.</summary>
public enum CausalLabel
{
    /// <summary>Ordinary activity.</summary>
    Benign,

    /// <summary>Benign activity designed to resemble malicious activity.</summary>
    BenignSuspicious,

    /// <summary>Adversary or insider activity.</summary>
    Malicious,
}
```

A child action inherits its parent's context, so its label and scenario step carry over.
Provenance (§12) persists the chain. The answer key and the instructor views read it.
**Learner-facing exports never contain labels, step identifiers, or Veyra internal IDs.**

### 6.3 Action catalog (Phase 1 set)

| Action kind | Platform namespace | Key effects |
|---|---|---|
| `windows.boot`, `windows.shutdown` | Platforms.Windows | Boot session, baseline processes, service starts, System log events |
| `windows.logon.interactive` / `.unlock` / `.remote-interactive` / `.network` / `.service` / `.batch` | Platforms.Windows | Kerberos/NTLM exchanges with DCs, logon sessions, split tokens, logon process trees, special-privilege events |
| `windows.logoff`, `windows.lock` | Platforms.Windows | Session end, 4634/4647, 4800/4801 |
| `windows.process.start` / `.exit` | Platforms.Windows | Process table, parent/child, token, image metadata from the software catalog |
| `windows.credential.validate` | Platforms.Windows | DC-side NTLM/Kerberos validation, bad-password counting, lockout |
| `windows.share.access` | Platforms.Windows | SMB session, network logon, share and file access |
| `windows.rdp.connect` | Platforms.Windows | NLA network logon, remote-interactive session, TerminalServices events |
| `ad.account.create` / `.enable` / `.disable` / `.reset-password` / `.unlock`, `ad.group.add-member` / `.remove-member` | Platforms.Windows | World changes plus directory-service audit observations |
| `net.dns.resolve` | Platforms.Network | Client cache, server query and forwarding, answers with TTL |
| `net.connect` (TCP/UDP flow) | Platforms.Network | Routing, NAT, firewall decisions, flow lifetime and bytes |
| `net.http.request` | Platforms.Network / Web | Proxy transaction (CONNECT or full URL), server access log |
| `linux.ssh.login` / `linux.sudo` / `linux.cron.run` | Platforms.Linux (Phase 2) | sshd, PAM, logind, sudo, cron messages |

### 6.4 Observation catalog (Phase 1 set)

`AuthenticationAttempted`, `KerberosTgtIssued`, `KerberosServiceTicketIssued`,
`KerberosPreAuthenticationFailed`, `CredentialValidated` (NTLM), `LogonSessionStarted`,
`LogonSessionEnded`, `SpecialPrivilegesAssigned`, `WorkstationLocked`/`Unlocked`,
`ProcessStarted`, `ProcessExited`, `NetworkFlowOpened`, `NetworkFlowClosed`,
`DnsQueryResolved`, `HttpTransaction`, `FirewallDecision`, `ShareAccessed`, `FileCreated`,
`FileModified`, `FileDeleted`, `AccountManaged`, `GroupMembershipManaged`, `AccountLockedOut`,
`ServiceInstalled`, `ScheduledTaskRegistered`, `SystemTimeChanged`, `RemoteSessionEvent`.

Every observation is a sealed record with **all** facts any sensor might need. A
`ProcessStarted`, for example, carries the process reference, image metadata, command line,
token, session, and parent reference. Sensors never re-derive facts from the world.

### 6.5 Handler specification format

Every handler has a **telemetry effect specification** in its platform specification under
`docs/specifications/platforms/` (written in Phase 0/1 by the owning agent). It uses this
format. The example is abridged:

> **windows.logon.interactive** (domain account, console, Kerberos available)
>
> | t offset | Observation | Sensor → record (if enabled by profile) |
> |---|---|---|
> | +0 ms | `KerberosTgtIssued` (TGT, PA-ENC-TIMESTAMP) | DC Security 4768 (`TargetUserName`, `IpAddress` as IPv4-mapped IPv6, `TicketEncryptionType` from account and DC policy) |
> | +4–15 ms | `KerberosServiceTicketIssued` (`host/WS-0142`) | DC Security 4769 (`ServiceName` WS-0142$) |
> | +20–60 ms | `LogonSessionStarted` (type 2, LUID L, LogonGuid G matching the DC tickets) | WS Security 4624. If the account is an admin: two sessions with linked LUIDs, `ElevatedToken`, and 4672 |
> | +60–400 ms | `ProcessStarted` userinit.exe → explorer.exe (userinit exits) | WS Security 4688 (if process auditing is on), Sysmon 1 (if enabled), with `LogonId` L |
> | +1–5 s (scheduled) | Drive mappings, startup applications | Separate actions |
>
> Preconditions: account enabled, not locked, allowed to log on to the host, within logon
> hours, host joined and a DC reachable (otherwise a cached logon, type 11). Failure branches:
> bad password (4625 0xC000006D/0xC000006A, DC 4771 0x18, bad-password count), locked
> (0xC0000234), disabled (0xC0000072), expired password (0xC0000071), clock skew (DC 4771
> 0x25; workstation 4625 sub-status 0xC0000133).

---

## 7. Sensors, records, and evidence

### 7.1 Routing

`ObservationRouter` sends each observation to the sensors that could see it, using
precomputed placement indexes. It does not ask every sensor:

| Observation scope | Candidate sensors |
|---|---|
| Host-local (process, logon, file, registry) | Sensors deployed on that host |
| Directory (Kerberos, NTLM validation, account management) | Sensors on the DC that handled it (DC selection follows site affinity) |
| Network flow | Endpoint sensors on initiator and responder, plus every network sensor on the routed path (filtering devices, proxy, network monitors), computed from `RoutingPolicy` and NAT state |
| DNS | Client host sensors, DNS server sensors, network sensors on the client→server and server→forwarder paths |
| Cloud | Tenant-level audit sensors |

### 7.2 Sensor contract

```csharp
namespace Veyra.Core.Telemetry;

/// <summary>A deployed source that renders observations into source-native records.</summary>
public interface ISensor
{
    /// <summary>Deployment identifier.</summary>
    SensorId Id { get; }

    /// <summary>Source schema identifier, for example "windows.security".</summary>
    SourceId Source { get; }

    /// <summary>Observation kinds this sensor can render (routing pre-filter).</summary>
    ObservationKindSet Interests { get; }

    /// <summary>
    /// Applies the sensor profile (audit policy, configuration filters) and writes zero or
    /// more records. Must be a deterministic function of the observation, the world view,
    /// sensor state, and the sensor's random stream.
    /// </summary>
    void Render(in ObservationEnvelope observation, SensorContext context);
}

/// <summary>Services available to a sensor while rendering.</summary>
public sealed class SensorContext
{
    /// <summary>Read-only world view at the observation time.</summary>
    public IWorldView World { get; }

    /// <summary>Clock of the host or appliance that records; null for service clocks.</summary>
    public HostClock? Clock { get; }

    /// <summary>Per-sensor random stream (latencies, jitter, vendor random identifiers).</summary>
    public DeterministicRandom Random { get; }

    /// <summary>True during warm-up; records are counted but not written.</summary>
    public bool IsWarmUp { get; }

    /// <summary>Queues a record for <paramref name="sink"/> at the given true write time.</summary>
    public void Write(SinkId sink, TelemetryRecord record, SimInstant writeTime);
}
```

### 7.3 Records

```csharp
namespace Veyra.Core.Telemetry;

/// <summary>Base type of all source-native records (typed per source family).</summary>
public abstract record TelemetryRecord
{
    /// <summary>Source schema identifier.</summary>
    public required SourceId Source { get; init; }

    /// <summary>Native timestamp as recorded: source clock, truncated to native precision.</summary>
    public required SimInstant Timestamp { get; init; }
}

/// <summary>A record with its run-scoped identity and per-sink write sequence.</summary>
public readonly record struct SequencedRecord(
    RecordId Id,
    SinkId Sink,
    long SinkSequence,
    SimInstant WriteTime,
    TelemetryRecord Record);
```

Typed record families (`WindowsEventRecord`, `SyslogRecord`, `ZeekRecord`,
`SquidAccessRecord`, `FirewallLogRecord`, `WebAccessRecord`, `CloudTrailRecord`,
`EntraSignInRecord`, `OktaSystemLogRecord`, `EndpointProcessRecord`, …) are specified in
[telemetry sources](../specifications/telemetry-sources.md). Native sequence fields such as
`EventRecordID` are **not** set by sensors. They are derived at flush time from
`SinkSequence` plus the sink's initial offset (§2.1), so they always follow write order.

### 7.4 Evidence stores

Evidence uses the same observation stream as telemetry. Evidence stores **accumulate
state**:

```csharp
namespace Veyra.Core.Evidence;

/// <summary>Accumulates artifact state from observations and snapshots it at acquisition time.</summary>
public interface IEvidenceStore
{
    /// <summary>Observation kinds that change this store.</summary>
    ObservationKindSet Interests { get; }

    /// <summary>Applies one observation (also during warm-up).</summary>
    void Apply(in ObservationEnvelope observation, EvidenceContext context);

    /// <summary>Writes the artifacts as they exist at <paramref name="acquisitionTime"/>.</summary>
    void Snapshot(SimInstant acquisitionTime, IEvidenceSink sink);
}
```

Examples: the file-system timeline store (creation, modification, and access times per
file, including the Windows "last access" update policy), scheduled task store (task XML
with `RegistrationInfo/Date` in host local time), shell history stores (PowerShell
PSReadLine, bash), the browser history store (top-level navigations from browser
processes), and mailbox stores. A scheduled task created by an adversary therefore appears
consistently as a 4698 event, a Sysmon 11 file create of the task file, the task XML in
evidence, and a step in the answer key, all from one `ScheduledTaskRegistered` observation.

---

## 8. Streaming, ordering, and back-pressure

```mermaid
flowchart LR
    eng[Engine thread<br/>actions → observations → sensors] --> sb[SinkBuffer per sink<br/>min-heap by WriteTime, EmitSeq]
    sb -- "watermark: flush WriteTime ≤ now" --> seq[Assign SinkSequence, RecordId]
    seq --> out[IRecordSink<br/>Application fan-out]
    out --> ch1[["bounded channel → canonical writer"]]
    out --> ch2[["bounded channel → export writers"]]
    out --> ch3[["bounded channel → streaming validators"]]
```

1. Sensors call `Write(sink, record, writeTime)`. The record enters that sink's min-heap,
   keyed by `(WriteTime, EmitSequence)`. `EmitSequence` is a global counter at render time.
2. Before each scheduler step at time `now`, the engine flushes every buffered record with
   `WriteTime ≤ now`. No later observation can produce an earlier write time, because write
   time ≥ observation time ≥ now. The emitted order is therefore final.
3. At flush, the sink assigns `SinkSequence` (0, 1, 2, …) and `RecordId = (sinkOrdinal << 40) | SinkSequence`
   ([event correlation §3](../specifications/event-correlation.md#3-identifiers)).
4. `IRecordSink.Write` hands the record to Application, which fans out to bounded channels.
   When consumers lag, `Write` blocks the engine thread. That is the back-pressure.
5. Memory stays bounded by `Σ sinks (record rate × maximum write latency)` plus channel
   capacity. Sources with long delivery delays (cloud batches) are the dominant term and are
   capped by their profile.

Warm-up records pass through the same path and advance sequences, but `IRecordSink` never
receives them.

---

## 9. Scenario execution

Scenario plans ([scenario DSL](../specifications/scenario-dsl.md)) are compiled before the
run, against the generated world:

1. **Preconditions** are checked against the world. If they fail, the run fails with
   VY3xxx diagnostics listing unmet requirements and compatible blueprints.
2. **Bindings** select entities with deterministic sampling (`scenario/<id>/bindings/<name>`).
3. **World modifications** become `WorldChange`s. Those at T0 or earlier (for example "this
   service account has a weak password") are applied before warm-up. Timed ones are
   scheduled.
4. **Timeline steps** become scheduled items with absolute times resolved from anchors,
   `after` relations, and distributions. Steps run as adversary or insider activities. Their
   actions go through the **same handlers** as benign behavior. A malicious logon is an
   ordinary logon whose cause is labeled `Malicious`.
5. **Interactions with benign behavior are real.** If a step locks out an account, the
   legitimate user's next logon fails, and their help-desk call (an administrator unlock
   activity) follows from the employee behavior's error handling.
6. After the run, **expectations** are evaluated against the written records. The
   **answer key** is instantiated from bindings, provenance, and concrete record IDs.

---

## 10. Determinism contract

| ID | Rule |
|---|---|
| D-1 | All randomness comes from `DeterministicRandom` streams opened from registered key paths (§4.1) |
| D-2 | Deterministic projects (Core, Content, Exporters) never read the wall clock, environment, culture, OS time zones, hardware properties, or files directly. This is enforced by banned APIs |
| D-3 | Transcendental math uses `DeterministicMath`. No `float`. Double→integer conversions use explicit floor or banker's rounding |
| D-4 | Ordering: scheduler ties use the scheduling sequence. Sinks use `(WriteTime, EmitSequence)`. Every output enumeration uses an explicit stable sort key. No ordering depends on hash codes or dictionary enumeration |
| D-5 | Parallelism happens only in Application pipeline stages that are pure functions of ordered input, with exactly one writer per output file. Thread count never affects output |
| D-6 | Text: UTF-8 without BOM. Line endings are part of each format's specification (LF for Veyra-native formats, CRLF where the native format uses it, such as email) |
| D-7 | **Digests are computed over uncompressed logical content.** Compressed container bytes (gzip, zip) may differ across platforms because compression implementations may choose different encodings. They are not part of the byte-identity guarantee |
| D-8 | `GeneratorEpoch` is incremented in any change that alters output bytes for identical inputs. CI compares golden digests and fails if output changes without an epoch bump |
| D-9 | Content packs are hashed byte-for-byte. LF normalization is enforced by `.gitattributes` and by pack validation, which rejects CR in text files |
| D-10 | The run identifier, wall-clock timestamps, host machine name, user name, install paths, and Veyra version strings appear only in the run manifest and Veyra's operational logs, never in generated artifacts |

---

## 11. Performance design

- **Allocation discipline in hot paths**: envelopes and keys are structs. Observation and
  record payloads are small sealed records. No LINQ, boxing, or closures in the
  scheduler, router, or sink buffers. Catalog strings (image paths, command-line templates,
  user agents) are interned once per run.
- **Formatting is not Core's job.** Records hold typed values. The expensive string, XML,
  and JSON work happens in Exporters, in parallel per output file.
- **Lazy planning** keeps the scheduler queue near one simulated day in size.
- **Indexes over scans**: placement indexes for routing, per-host arrays for runtime state,
  and precomputed alias tables for categorical sampling.
- **Benchmarks** cover the scheduler, RNG, distributions, router, the sensor render path,
  and an end-to-end small-business day, with regression budgets
  ([testing §7](09-testing-and-validation.md#7-performance-testing)).

---

## 12. Engine-level contracts

```csharp
namespace Veyra.Core.Simulation;

/// <summary>Runs one simulation from a fully compiled setup.</summary>
public sealed class SimulationEngine
{
    /// <summary>Creates an engine. Validates the setup and throws on programming errors.</summary>
    public SimulationEngine(SimulationSetup setup);

    /// <summary>
    /// Runs on the calling thread until the window ends or cancellation is requested.
    /// Returns a summary; outputs are streamed through <paramref name="output"/>.
    /// </summary>
    public SimulationSummary Run(ISimulationOutput output, CancellationToken cancellationToken);
}

/// <summary>Everything the engine needs, already resolved and compiled.</summary>
public sealed record SimulationSetup(
    WorldSnapshot World,
    ContentCatalog Content,
    ImmutableArray<ScenarioPlan> Scenarios,
    SimulationWindow Window,
    RandomStreamKey Seed,
    SimulationOptions Options);

/// <summary>Warm-up start, window start (T0), window end, and evidence acquisition time.</summary>
public sealed record SimulationWindow(
    SimInstant WarmUpStart,
    SimInstant Start,
    SimInstant End,
    SimInstant AcquisitionTime);

/// <summary>Ports through which the engine streams its outputs.</summary>
public interface ISimulationOutput
{
    /// <summary>Receives records in per-sink write order. May block (back-pressure).</summary>
    IRecordSink Records { get; }

    /// <summary>Receives provenance entries.</summary>
    IProvenanceSink Provenance { get; }

    /// <summary>Receives evidence artifacts at acquisition time.</summary>
    IEvidenceSink Evidence { get; }

    /// <summary>Receives world changes applied during the run.</summary>
    IWorldChangeSink WorldChanges { get; }

    /// <summary>Receives throttled progress snapshots.</summary>
    IProgress<SimulationProgress> Progress { get; }
}

/// <summary>Receives sequenced records.</summary>
public interface IRecordSink
{
    /// <summary>Writes one record. Called in per-sink write order on the engine thread.</summary>
    void Write(in SequencedRecord record);

    /// <summary>Signals that no more records will be written to <paramref name="sink"/>.</summary>
    void Complete(SinkId sink);
}

/// <summary>Receives the causal graph.</summary>
public interface IProvenanceSink
{
    /// <summary>Records an executed action.</summary>
    void Action(in ActionProvenance entry);

    /// <summary>Records an emitted observation.</summary>
    void Observation(in ObservationProvenance entry);

    /// <summary>Records a written record.</summary>
    void Record(in RecordProvenance entry);
}

/// <summary>Provenance of one executed action.</summary>
public readonly record struct ActionProvenance(
    ActionId Id,
    ActivityId Activity,
    ActionId? Parent,
    ActionKind Kind,
    ActorRef Actor,
    SimInstant Start,
    CausalLabel Label,
    ScenarioStepRef? ScenarioStep,
    string CausalPath);

/// <summary>Provenance of one emitted observation.</summary>
public readonly record struct ObservationProvenance(
    ObservationId Id,
    ActionId Action,
    ObservationKind Kind,
    SimInstant Time);

/// <summary>Provenance of one written record. Enough to re-derive its recorded timestamp exactly.</summary>
public readonly record struct RecordProvenance(
    RecordId Record,
    ObservationId Observation,
    SensorId Sensor,
    int OrdinalInObservation,
    SimInstant ObservationTime,
    TimeSpan GenerationLatency,
    SimInstant WriteTime);

/// <summary>Throttled progress snapshot.</summary>
public readonly record struct SimulationProgress(
    SimInstant SimulatedTime,
    double FractionComplete,
    long ActionsExecuted,
    long ObservationsEmitted,
    long RecordsWritten,
    int ScheduledItemsPending);
```

### 12.1 Failure semantics

| Condition | Behavior |
|---|---|
| Cancellation | The engine stops at the next check (≤ 4,096 items). It flushes nothing further and returns `SimulationSummary { Outcome = Cancelled }`. Application deletes or quarantines partial outputs per user setting |
| Unmet scenario precondition | Detected at compile time, before the engine starts. Not an engine error |
| Handler precondition failure (for example, account disabled) | A **normal outcome**: failure observations are emitted, as on a real system |
| Invariant violation (a bug: PID collision, negative duration, causality loop) | Throws `SimulationInvariantException` with the invariant ID, simulated time, and causal chain. The job marks the run *Failed* and writes a diagnostic bundle |
