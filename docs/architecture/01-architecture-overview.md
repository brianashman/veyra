# Veyra Architecture Overview

| | |
|---|---|
| Status | **Proposed**. Awaiting owner approval before implementation starts |
| Date | 2026-12-21 |
| Audience | Implementation agents and teams, reviewers, content authors |
| Normative language | **MUST**, **MUST NOT**, **SHOULD**, **MAY** as in RFC 2119 |

This is the entry point to the Veyra design. It explains what Veyra is, how it is shaped,
and where each decision is specified in detail. If this overview and a specification
disagree, the specification wins. Fix the overview in the same change.

---

## 1. Purpose and scope

Veyra generates **entirely synthetic but realistic** organizations, telemetry, incidents,
forensic evidence, documents, and interactive exercises for people learning
cybersecurity, IT operations, and software engineering without access to an enterprise
environment.

Veyra is **not** a log randomizer. Every artifact has a cause:

```
Organization and history  →  actors with behaviors  →  actions on a simulated world
     →  observations of what happened  →  sensors that saw it  →  source-native records and evidence
```

A learner who pivots from a firewall log entry to a DNS query, a process creation, a logon
session, and a file on disk finds one coherent story. The identifiers, timestamps, process
relationships, and sessions all agree, because one simulated action produced all of them.

### 1.1 In scope

- Simulating organizations and how they change over time: people, identities, hosts,
  networks, services, schedules, behaviors, and administrative history.
- Telemetry with source-specific schemas: Windows Security, Sysmon, PowerShell, Linux
  authentication, DNS, proxy, firewall, web server, cloud audit, and endpoint process
  telemetry.
- Defensive investigation scenarios, including benign false-positive investigations,
  with narratives, ATT&CK mappings, hints, and separate answer keys.
- Forensic evidence that matches the telemetry: file-system timelines, configuration
  files, scripts, documents, email, shell history, and scheduled tasks.
- Export, replay, an analysis workbench, study and challenge modes, and run history and
  comparison.
- A command line (Native AOT) and a desktop GUI (Avalonia) that share one application layer.

### 1.2 Non-goals

- Veyra never implements malware, exploits, working payloads, credential-theft code, or
  evasion techniques. Malicious activity exists only as **telemetry and evidence of its
  effects** ([synthetic data policy](../specifications/synthetic-data-policy.md)).
- No live network interaction with real third-party systems. Replay sends data only to
  targets the user configures ([module specifications, M10](../specifications/module-specifications.md#m10-event-replay)).
- No runtime code plugins. Extensibility comes from data-only content packs plus
  source contributions ([ADR-0021](../adr/0021-data-only-content-packs.md)).
- No dependency on generative-AI services at runtime.
- No packet capture (PCAP) generation, binary disk images, or memory images in the
  roadmap through Phase 5. Phase 3 adds parsed or processed representations of host
  evidence. EVTX binary export comes after the XML/JSON forms are validated.

---

## 2. Architectural drivers

### 2.1 Priorities (strictly ordered)

| # | Priority | Architectural consequence |
|---|---|---|
| 1 | **Realism and accuracy** | Artifacts are produced by construction from simulated causes (§6). Each source has its own record schema and validator ([telemetry sources](../specifications/telemetry-sources.md)). Realism claims that have not been verified are tracked in a verification register. A release never trades realism for volume. |
| 2 | **Visual quality and UX** | A dedicated design system and information architecture ([GUI IA](06-gui-information-architecture.md)), a polished CLI presentation layer ([CLI](05-cli-command-structure.md)), and progress, cancellation, and error states designed up front. |
| 3 | **Feature breadth** | Delivered by phase, after a small, fully realistic vertical slice ([roadmap](../roadmap/roadmap.md)). |
| 4 | **Extensibility** | Data-driven blueprints, behaviors, datasets, scenarios, and sensor profiles in versioned content packs ([content packs](../specifications/content-packs.md)). |
| 5 | **Code quality** | Strict layering enforced by analyzers and architecture tests, warnings as errors, public API tracking, and snapshot and invariant testing ([testing](09-testing-and-validation.md)). |

When priorities conflict, the higher one wins. Example: a generator that cannot yet produce
realistic Kerberos ticket-encryption fields for a given domain controller build **MUST** omit
that build from its supported set. It must not emit plausible-looking but wrong values.

### 2.2 Quality attribute scenarios

| ID | Attribute | Scenario | Response measure |
|---|---|---|---|
| QA-1 | Realism | An experienced analyst reviews 200 sampled records per source from a Phase 1 run | No schema defects. Every cross-source pivot resolves. Rubric findings fall below the threshold in [acceptance criteria](../roadmap/acceptance-criteria.md) |
| QA-2 | Determinism | The same inputs are run on Windows x64, Linux x64, and macOS arm64 | The canonical dataset digests are byte-identical |
| QA-3 | Scalability | A 1,000-employee, 30-day run with verbose sensors | Memory is bounded no matter how long the run is (streaming). Throughput meets the targets in §9.8 |
| QA-4 | Responsiveness | The user starts a generation in the GUI | Progress appears within 250 ms. Cancellation takes effect within 1 s. The UI thread is never blocked for more than 50 ms |
| QA-5 | Extensibility | An author adds a new environment blueprint or scenario | No code changes. `veyra content validate` reports precise, located diagnostics |
| QA-6 | Maintainability | A team changes Exporters internals | No other project changes. Public API files show any contract delta |
| QA-7 | Safety | A content pack contains a real public IP address or a base64 blob that decodes to a PE header | Content validation fails with a safety diagnostic (VY15xx) |
| QA-8 | Portability | The CLI is published for win-x64, linux-x64, and osx-arm64 | Native AOT builds with zero trim or AOT warnings |

---

## 3. System context

```mermaid
flowchart LR
    learner([Learner])
    instructor([Instructor / content author])
    subgraph veyra[Veyra on the user's machine]
        cli[veyra CLI<br/>Native AOT]
        gui[Veyra desktop GUI<br/>Avalonia]
        data[(Local data directory<br/>runs · content · SQLite catalog)]
    end
    siem[(User-configured tools<br/>SIEM, log shipper, file tail)]
    packs[[Content packs<br/>folders or .veyrapack files]]

    learner --> gui
    learner --> cli
    instructor --> cli
    instructor --> packs
    packs --> veyra
    cli --> data
    gui --> data
    cli -- "replay (opt-in, user targets only)" --> siem
    gui -- "replay (opt-in, user targets only)" --> siem
```

Veyra runs entirely locally. It makes no network calls of its own: no update checks, no
telemetry, and no content download. The only outbound traffic is **replay**, which sends to
targets the user configures and defaults to loopback or private addresses
([module specifications, M10](../specifications/module-specifications.md#m10-event-replay)).

---

## 4. Core concepts

The [domain model](03-domain-model.md) gives full definitions. This vocabulary is used
throughout the documentation and code:

| Term | Meaning |
|---|---|
| **World** | The simulated organization: people, accounts, groups, hosts, networks, services, documents, and their history. Its state at time *t* is the T0 snapshot plus the world changes applied up to *t*. |
| **Actor** | Something that acts: an employee, an administrator, an automated job, the OS itself, an external party, or an adversary. |
| **Behavior** | Logic that plans an actor's activities from schedules and statistical profiles. |
| **Activity** | A meaningful unit of work, such as "morning logon" or "browse a vendor portal". It expands into actions. |
| **Action** | One state-changing operation on the world, such as an interactive logon, a process start, a DNS resolution, or a group membership change. An action handler encodes how real systems behave. |
| **Observation** | A source-agnostic fact that an action produced, such as `LogonSessionStarted` or `ProcessStarted`. |
| **Sensor** | A deployed telemetry or evidence source with a configuration, for example Windows Security auditing under an audit policy on host WS-0142, Sysmon with a configuration profile, or the edge firewall. It decides what it sees and renders source-native records. |
| **Sink** | One log destination with its own sequence and clock, for example `WS-0142/Security` or `fw-edge-01/filterlog`. |
| **Record** | One source-native telemetry entry in a source-specific schema. |
| **Evidence** | A point-in-time state artifact, such as a file, registry value, browser history, shell history, scheduled task, or mailbox. Evidence comes from the same observations as records. |
| **Scenario** | A data-defined storyline: preconditions, world modifications, a timeline of actions, expectations, hints, and an answer key. |
| **Content pack** | A versioned, data-only bundle of blueprints, behaviors, datasets, catalogs, templates, sensor profiles, and scenarios. |
| **Run** | One generation execution with a fixed specification, seed, and content lock. |
| **Canonical dataset (VCD)** | The persisted, source-native record stream of a run. It is the single source of truth for exports, replay, and the workbench ([ADR-0023](../adr/0023-canonical-dataset.md)). |
| **Provenance** | Ground-truth links from records to observations, actions, activities, and scenario steps. Only instructors see it. |

---

## 5. Solution structure

Veyra has ten projects with strictly directed dependencies. The
[solution dependency specification](02-solution-dependencies.md) contains the diagram, the
allowed-reference matrix, and the enforcement rules.

| Project | Role | IO | AOT closure |
|---|---|---|---|
| **Veyra.Core** | Domain model, world simulation, simulation engine, behaviors, actions, observations, sensors, typed records, evidence state, scenario execution, correlation, deterministic randomness, time, validation. **Zero third-party dependencies.** | None | Yes |
| **Veyra.Content** | Content-pack format: YAML/JSON parsing through a restricted YAML profile, DTOs, validation including safety lint, compilation into Core definitions, the built-in packs as embedded resources, and JSON Schema export | Streams only | Yes |
| **Veyra.Exporters** | Formatters and writers for every export format, the canonical dataset reader and writer, and learner/instructor packaging | Streams only | Yes |
| **Veyra.Replay** | Replay sessions, pacing, time rebasing, and replay targets (file, stdout, syslog, HTTP collectors) | Network and file (targets) | Yes |
| **Veyra.Application** | Use cases shared by the CLI and GUI: run planning and generation jobs, progress and cancellation, run catalog and comparison, export, replay control, workbench queries, challenges, and settings. Defines the persistence and storage ports. | Through ports | Yes |
| **Veyra.Infrastructure** | Implementations of the ports: SQLite (catalog, workbench index), file-system stores, content discovery, logging, settings, wall clock, and the composition root helper | Yes | Yes |
| **Veyra.Cli** | Native AOT command-line host (System.CommandLine plus Spectre.Console) | Console | Host |
| **Veyra.Gui** | Avalonia desktop host (MVVM, CommunityToolkit.Mvvm), JIT | UI | No (JIT) |
| **Veyra.Tests** | Unit, invariant, snapshot, architecture, determinism, realism, and GUI-headless tests | Test | No |
| **Veyra.Benchmarks** | BenchmarkDotNet performance suites with regression budgets | Bench | No |

---

## 6. The generation pipeline

### 6.1 End-to-end flow

```mermaid
flowchart TB
    spec[Run specification<br/>blueprint · scenarios · window · seed · sensors · exports] --> resolve
    subgraph APP[Veyra.Application: GenerationJob]
        resolve[1 Resolve and lock content<br/>Veyra.Content] --> world
        world[2 Generate world at T0 incl. history<br/>Core.Environment] --> plan
        plan[3 Compile scenarios: preconditions,<br/>bindings, world modifications, timeline<br/>Core.Scenarios] --> sim
        sim[4 Simulate T0-warmup to T_end<br/>Core.Simulation: behaviors → actions →<br/>observations → sensors → sink buffers] --> fan
        fan[5 Fan-out ordered records<br/>bounded channels per sink] --> canon & exp
        canon[6a Canonical dataset + provenance<br/>Veyra.Exporters] --> val
        exp[6b Requested export formats<br/>Veyra.Exporters] --> val
        val[7 Validation: schema, invariants,<br/>scenario expectations, safety] --> fin
        fin[8 Evidence snapshots, answer key,<br/>manifest, digests, catalog entry]
    end
    fin --> idx[9 Optional: workbench index<br/>Veyra.Infrastructure SQLite]
```

Stages 4–6 stream. The engine never holds the whole dataset in memory. Records leave
the engine in per-sink write order through a watermark-based reordering buffer
([simulation engine §8](04-simulation-engine.md#8-streaming-ordering-and-back-pressure)).

### 6.2 One action, many artifacts

Below, a domain user unlocks a workstation and then opens a file on a share. Every arrow is
causally linked by provenance, and the shared identifiers are guaranteed by
[event correlation](../specifications/event-correlation.md).

```mermaid
sequenceDiagram
    autonumber
    participant B as Behavior (person p-0042)
    participant E as Engine
    participant H as Action handlers (Windows/AD)
    participant S as Sensors
    participant K as Sinks
    B->>E: schedule Activity "start of day" at 08:41:13 local
    E->>H: InteractiveLogon(account a-0042, host WS-0142)
    H->>H: Kerberos AS-REQ/TGS-REQ against DC, allocate LUID 0x2A7F31C, LogonGuid G
    H-->>E: observations: KerberosTgtIssued, KerberosServiceTicketIssued, LogonSessionStarted, ProcessStarted(userinit, explorer)
    E->>S: route observations by placement (host, DC, network path)
    S->>K: DC01/Security 4768, 4769 (LogonGuid G, IpAddress ::ffff:10.20.4.31)
    S->>K: WS-0142/Security 4624 type 2 (TargetLogonId 0x2A7F31C, LogonGuid G)
    S->>K: WS-0142/Sysmon 1 userinit.exe and explorer.exe (LogonId 0x2A7F31C)
    E->>H: (+00:00:04.2) ShareAccess(\\FS01\Finance) by explorer.exe (drive mapping)
    H-->>E: observations: NetworkFlowOpened (445/tcp), LogonSessionStarted (type 3 on FS01), ShareAccessed
    S->>K: FS01/Security 4624 type 3 + 5140, WS-0142/Sysmon 3 (explorer.exe → 10.20.1.12:445)
```

### 6.3 Determinism

A run is a pure function of these inputs:

```
(GeneratorEpoch, content lock (pack ids + versions + SHA-256), normalized run specification incl. seed)
```

Identical inputs produce byte-identical canonical datasets and exports on every supported
OS and CPU architecture, at any degree of parallelism
([ADR-0006](../adr/0006-deterministic-generation.md),
[simulation engine §10](04-simulation-engine.md#10-determinism-contract)). The run identifier,
wall-clock timestamps, and machine details appear only in the run manifest. They never
appear in generated artifacts.

---

## 7. Feature modules

The eleven feature modules from the brief map onto projects as follows. The
[module specifications](../specifications/module-specifications.md) give each module's
responsibilities, contracts, dependencies, input and output formats, acceptance tests,
and owner.

| # | Module | Primary home | Supporting projects |
|---|---|---|---|
| M01 | Simulation engine | Core (`Simulation`, `Behaviors`, `Time`, `Randomness`) | Application (job orchestration) |
| M02 | Event and scenario generator | Core (`Platforms.*`, `Telemetry.*`, `Scenarios`) | Content (DSL), Application |
| M03 | Environment generator | Core (`Environment`, `World`) | Content (blueprints, datasets) |
| M04 | Forensic evidence generator | Core (`Evidence`) | Exporters (evidence formats) |
| M05 | Export system | Exporters | Application (export jobs), Infrastructure (output store) |
| M06 | CLI | Cli | Application |
| M07 | Desktop GUI | Gui | Application |
| M08 | Analysis workbench | Application (`Workbench`) + Gui (`Features/Workbench`) | Infrastructure (SQLite index) |
| M09 | Study and challenge modules | Application (`Challenges`) + Gui (`Features/Learn`) | Core (answer keys), Content (questions) |
| M10 | Event replay | Replay | Application, Exporters |
| M11 | Run history and comparison | Application (`Runs`) | Infrastructure (catalog), Gui, Cli |

---

## 8. Layering rules (summary)

1. **Core depends on nothing** except the .NET base class library. It performs no
   file-system, network, database, console, or UI access, uses no reflection-based
   registration, and does not read the wall clock. Banned-API analyzers and IL-level
   architecture tests enforce this ([ADR-0004](../adr/0004-core-isolation.md)).
2. **Content and Exporters are IO-free.** They consume and produce `Stream`s supplied by
   Infrastructure through ports.
3. **Application is the only orchestrator.** It owns threading, cancellation, progress,
   jobs, and the generation pipeline. The CLI and GUI call Application services only. They
   never call Core, Content, or Exporters directly. The one exception is read-only
   view-model mapping of public result types.
4. **Infrastructure implements ports** that Application, Content, and Exporters define. It
   also provides a single composition helper that both hosts use, so the CLI and GUI are
   wired identically.
5. **Hosts are thin.** No business rules live in Veyra.Cli or Veyra.Gui.

---

## 9. Cross-cutting concerns

### 9.1 Realism by construction, verified by validation

- Generators only produce records through sensors that render observations. There is no API
  for emitting a free-form record.
- Each source has a field-level schema and consistency rules
  ([telemetry sources](../specifications/telemetry-sources.md)). Every generated record is
  validated in tests. Release runs are validated end to end.
- Cross-source consistency is specified as numbered invariants
  ([event correlation](../specifications/event-correlation.md)) and checked by streaming
  validators.
- Facts about real-world formats that have not been confirmed against a reference
  (manifest extraction, public corpora, vendor documentation) are listed in the
  **Realism Verification Register** (`VR-xxx` items). Sources whose VR items are not closed
  are labeled *preview* in the UI.

### 9.2 Safety

[ADR-0022](../adr/0022-synthetic-data-policy.md) and the
[synthetic data policy](../specifications/synthetic-data-policy.md) apply to all generated
content:

- Every organization, person, and infrastructure element uses reserved or synthetic
  namespaces. Examples: RFC 5737/3849/9637 documentation addresses, RFC 2544 benchmarking
  space, the `.example`, `.test`, `.invalid`, and `.internal` names, and fictional phone
  ranges.
- No working payloads, exploit code, shellcode, credential-theft implementations, or real
  malware hashes. Malicious artifacts are inert surrogates.
- A content safety linter (VY15xx diagnostics) runs on every pack load and in CI.

### 9.3 Errors and diagnostics

- **Expected failures** are returned as `Diagnostic` values inside `OperationResult<T>`.
  Examples: invalid content, unmet scenario preconditions, missing runs.
- **Programming errors and broken invariants** throw. Core throws
  `SimulationInvariantException`. The job marks the run *Failed*, keeps partial outputs in a
  quarantine folder, and writes a diagnostic bundle.
- Diagnostic codes are stable and documented. Ranges:

| Range | Area |
|---|---|
| VY1000–VY1499 | Content parsing, schema, references, DSL semantics |
| VY1500–VY1599 | Content safety lint |
| VY2000–VY2999 | World and environment generation |
| VY3000–VY3999 | Simulation and scenario execution |
| VY4000–VY4999 | Telemetry record validation (per source) |
| VY5000–VY5999 | Correlation invariants |
| VY6000–VY6999 | Export |
| VY7000–VY7999 | Replay |
| VY8000–VY8999 | Application, jobs, runs, challenges |
| VY9000–VY9999 | Infrastructure, IO, persistence, environment (doctor) |

### 9.4 Logging

Veyra's **own** operational logs go through `Microsoft.Extensions.Logging` with
source-generated `LoggerMessage` methods, and are written to rolling files in the data
directory ([ADR-0013](../adr/0013-logging.md)). Core does not log. It reports through the
diagnostics and progress ports. Operational logs never contain generated content beyond
identifiers.

### 9.5 Configuration and data locations

| OS | Default data directory | Override |
|---|---|---|
| Windows | `%LOCALAPPDATA%\Veyra` | `--data-dir`, `VEYRA_DATA_DIR` |
| Linux | `$XDG_DATA_HOME/veyra` (default `~/.local/share/veyra`) | same |
| macOS | `~/Library/Application Support/Veyra` | same |

Settings are stored as JSON (`settings.json`) and serialized with source-generated
`System.Text.Json` ([ADR-0010](../adr/0010-json-source-generation.md)). Layout:
`runs/`, `content/` (user-installed packs), `catalog.db`, `logs/`, `cache/`
([export and run layout](../specifications/export-and-run-layout.md)).

### 9.6 Concurrency model

- The simulation engine runs on one dedicated thread per run. Core is single-threaded by
  rule (banned APIs).
- Application runs a pipeline of bounded `System.Threading.Channels` stages: engine →
  per-sink fan-out → formatting and writing (parallel per output file) → validation
  (parallel per sink). Back-pressure blocks the engine thread when consumers lag.
- Parallel stages merge deterministically: each output file has exactly one writer, and
  every global ordering uses explicit keys.
- The job scheduler runs one generation job at a time by default (`maxConcurrentGenerations`
  setting). Export, indexing, and replay jobs may run alongside it.

### 9.7 Security of the tool itself

Content packs and imported runs are **untrusted input**:

- The YAML profile disallows aliases, anchors, merge keys, custom tags, and documents over
  the size limits, which blocks alias-expansion bombs ([ADR-0011](../adr/0011-yaml-authoring-profile.md)).
- Pack archive extraction rejects absolute paths, `..` segments, symbolic links, device
  names, and entries whose total uncompressed size exceeds limits (zip-slip and zip-bomb
  protections).
- The template engine is logic-less and cannot reach the file system or reflection.
- Workbench queries compile to parameterized SQL over an allow-listed field set. User
  text never becomes SQL.
- Replay network targets require explicit configuration. Sending to a non-private
  address requires a confirmation flag (`--allow-public-target`).
- Generated scripts and documents are never executed or opened automatically.

### 9.8 Performance and memory targets

These are **targets** for the Phase 1 reference machine (8+ performance cores, NVMe SSD).
They are measured by Veyra.Benchmarks and are not yet claims:

| Metric | Target |
|---|---|
| Engine throughput (observations, single thread) | ≥ 300,000/s |
| End-to-end records written (canonical JSONL plus one export) | ≥ 150,000/s |
| Peak working set, any run length | ≤ 1.5 GB |
| World generation, 1,000 employees | ≤ 5 s |
| CLI cold start (`veyra --version`, AOT) | ≤ 60 ms |

### 9.9 Versioning

| Version | Scope | Rule |
|---|---|---|
| Application version | Product | SemVer. 0.x until Phase 5 |
| `GeneratorEpoch` | Output determinism | Integer. Incremented by any change that alters output bytes for identical inputs. Recorded in every manifest |
| Content API (`apiVersion: veyra/v1`) | All content kinds | Additive changes only within v1. Breaking changes need v2 plus a migration command |
| Canonical dataset format (`vcd/1`) | Persisted runs | Readers support all previous versions |
| CLI JSON output (`veyra.cli/1`) | Scripting contract | Additive only within a major version |

### 9.10 Accessibility and localization

- The GUI meets the accessibility requirements in [GUI IA §9](06-gui-information-architecture.md#9-accessibility):
  automation names on every interactive element, full keyboard operation, WCAG 2.2 AA
  contrast in both themes, color never the only signal, and text scaling up to 200%.
- The UI and CLI ship in English first. UI strings live in resources from day one.
- Generated artifacts are **en-US** source formats in Phase 1–4, because log message
  templates (such as Windows event messages) are localized by the OS. Additional OS
  locales are a content-pack concern scheduled after Phase 5.

---

## 10. Deployment

| Artifact | Form | Targets |
|---|---|---|
| `veyra` CLI | Native AOT single executable plus the `e_sqlite3` native library | win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64 |
| Veyra GUI | Framework-dependent or self-contained JIT build, ReadyToRun | win-x64, linux-x64, osx-arm64 |
| Built-in content | Embedded in Veyra.Content (`veyra.core` pack) | All |

Native AOT must be compiled on the target OS. CI builds each RID on a matching runner.
Releases are **not** published during the design and early phases
([roadmap](../roadmap/roadmap.md)).

---

## 11. Key risks

| Risk | Impact | Mitigation |
|---|---|---|
| Format details vary by OS build or patch level (for example, Kerberos event fields added in 2025 updates) | Wrong-looking data | Sensor profiles are keyed by OS build. Manifest extraction from reference systems. VR register. Unverified builds are marked preview |
| A third-party package breaks Native AOT | CLI cannot ship | Phase 0 AOT spike is a gate. Fallbacks documented per package ([AOT report](08-native-aot-compatibility.md)) |
| Cross-platform floating-point differences | Determinism broken | `DeterministicMath`, banned `System.Math` transcendental functions, cross-OS digest tests |
| Scope creep across eleven modules | A realistic core never ships | Phase gates. Phase 1 is one blueprint, one scenario family, and a small source set, done completely |
| Content repetitiveness | Artifacts feel fake | Organization knowledge graph, weighted corpora, grammar-based text, and repetition metrics in validation ([content packs §8](../specifications/content-packs.md#8-anti-repetition-requirements)) |
| Single developer environment lacks a stable .NET 10 SDK | Cannot build | README prerequisites. `global.json` pins SDK 10.0.405 |

---

## 12. Document map

| Deliverable | Document |
|---|---|
| 1. Architecture | This document |
| 2. Solution dependency diagram | [02-solution-dependencies.md](02-solution-dependencies.md) |
| 3. Domain model | [03-domain-model.md](03-domain-model.md) |
| 4. Simulation engine | [04-simulation-engine.md](04-simulation-engine.md) |
| 5. Event correlation | [../specifications/event-correlation.md](../specifications/event-correlation.md) |
| 6. Scenario DSL | [../specifications/scenario-dsl.md](../specifications/scenario-dsl.md) |
| 7. Content packs | [../specifications/content-packs.md](../specifications/content-packs.md) |
| 8. CLI command structure | [05-cli-command-structure.md](05-cli-command-structure.md) |
| 9. GUI information architecture | [06-gui-information-architecture.md](06-gui-information-architecture.md) |
| 10. NuGet dependency evaluation | [07-dependency-evaluation.md](07-dependency-evaluation.md) |
| 11. Native AOT compatibility report | [08-native-aot-compatibility.md](08-native-aot-compatibility.md) |
| 12. ADRs | [../adr/README.md](../adr/README.md) |
| 13. Testing and validation | [09-testing-and-validation.md](09-testing-and-validation.md) |
| 14. Roadmap | [../roadmap/roadmap.md](../roadmap/roadmap.md) |
| 15. Agent ownership | [10-agent-ownership.md](10-agent-ownership.md) |
| 16. Acceptance criteria | [../roadmap/acceptance-criteria.md](../roadmap/acceptance-criteria.md) |
| Realism: source schemas and validation | [../specifications/telemetry-sources.md](../specifications/telemetry-sources.md) |
| Safety | [../specifications/synthetic-data-policy.md](../specifications/synthetic-data-policy.md) |
| Export formats and run layout | [../specifications/export-and-run-layout.md](../specifications/export-and-run-layout.md) |
| Per-module contracts | [../specifications/module-specifications.md](../specifications/module-specifications.md) |
