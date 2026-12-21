# Module Specifications (M01–M11)

| | |
|---|---|
| Status | Proposed |
| Scope | The eleven feature modules from the brief: responsibilities, public contracts, dependencies, inputs and outputs, acceptance tests, and ownership boundaries |
| Related | [Architecture overview §7](../architecture/01-architecture-overview.md#7-feature-modules), [agent ownership](../architecture/10-agent-ownership.md), [acceptance criteria](../roadmap/acceptance-criteria.md) |

Every module follows the same rules:

- Contracts named here are **public API** tracked by PublicApiAnalyzers. Changing them needs a
  [contract change proposal](../architecture/10-agent-ownership.md#5-contract-change-process).
- Expected failures return `OperationResult<T>` with `Diagnostic` values. Broken invariants throw.
- Hosts (CLI, GUI) reach modules **only** through the Application services in §0.

---

## §0 Application service façade (shared by CLI and GUI)

```csharp
namespace Veyra.Application;

/// <summary>Result of an operation: a value or diagnostics (or both, for warnings).</summary>
public sealed class OperationResult<T>
{
    /// <summary>True when no diagnostic has Error severity.</summary>
    public bool Succeeded { get; }

    /// <summary>The value when succeeded.</summary>
    public T? Value { get; }

    /// <summary>All diagnostics, in emission order.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; }
}

/// <summary>Background jobs (generation, export, indexing, replay) with progress and cancellation.</summary>
public interface IJobManager
{
    /// <summary>Starts a job. Work runs off the caller's thread.</summary>
    JobHandle<TResult> Start<TResult>(JobDescriptor descriptor, Func<IJobContext, CancellationToken, Task<OperationResult<TResult>>> work);

    /// <summary>Current jobs, newest first.</summary>
    IReadOnlyList<JobSnapshot> GetJobs();

    /// <summary>Raised on job state or progress change, throttled to at most 10 per second per job.</summary>
    event EventHandler<JobChangedEventArgs>? JobChanged;

    /// <summary>Requests cancellation. Returns false if the job is unknown or finished.</summary>
    bool TryCancel(JobId id);
}
```

| Service | Module | Main operations |
|---|---|---|
| `IGenerationService` | M01–M04 | `PlanAsync(RunRequest)` → `RunPlan` with estimates and diagnostics. `StartGeneration(RunPlan)` → `JobHandle<RunResult>` |
| `ICatalogBrowser` | M02, M03 | List and describe blueprints, scenarios, sensor postures, and parameters |
| `IExportService` | M05 | `StartExport(RunRef, ExportRequest)`, `StartBundle(RunRef, BundleKind)` |
| `IWorkbenchService` | M08 | `EnsureIndex`, `QueryAsync`, `GetRecordAsync`, `PivotAsync`, `RunDetectionAsync`, bookmarks and notes |
| `IChallengeService` | M09 | `StartAsync`, `AnswerAsync`, `RevealHintAsync`, `SubmitAsync`, `GetResultAsync` |
| `IReplayService` | M10 | `CreateSession`, `Start`, `Pause`, `Resume`, `Stop`, `GetStatus` |
| `IRunCatalogService` | M11 | `ListAsync`, `GetAsync`, `TagAsync`, `NoteAsync`, `DeleteAsync`, `ReindexAsync`, `VerifyAsync`, `RegenerateAsync` |
| `IComparisonService` | M11 | `CompareAsync(RunRef a, RunRef b)` → `RunComparison` |
| `IContentService` | Content | `ListPacks`, `ValidateAsync`, `InstallAsync`, `RemoveAsync`, `ExportSchemasAsync`, `ExplainDiagnostic` |
| `ISettingsService`, `IEnvironmentDiagnostics` | Cross-cutting | Settings get/set/export; `doctor` checks |

Ownership: AG-12 owns §0 and all services except `IWorkbenchService` and `IChallengeService`
(AG-16), `IReplayService` (AG-17), and `IContentService` (AG-09).

---

## M01 Simulation engine

**Responsibilities.** Deterministic discrete-event execution of a world over a window:
scheduling, time and time zones, host clocks, randomness, distributions, behavior
planning, action dispatch, observation routing, sensor rendering, sink ordering, evidence
accumulation, provenance, and progress ([simulation engine](../architecture/04-simulation-engine.md)).

**Public contracts.** `SimulationEngine`, `SimulationSetup`, `SimulationWindow`,
`ISimulationOutput`, `IRecordSink`, `IProvenanceSink`, `SimulationProgress`, `ActionRequest`,
`IActionHandler<T>`, `ActionRegistry`, `ActionContext`, `CausalContext`, `ISensor`,
`SensorContext`, `IEvidenceStore`, `DeterministicRandom`, `RandomStreamKey`,
`IDistribution<T>`, `DeterministicMath`, `SimInstant`, `TimeZoneRules`, `BusinessCalendar`,
`HostClock`.

**Dependencies.** Core only (BCL). No third-party packages.

**Inputs and outputs.** Input: `SimulationSetup` (world snapshot, compiled content,
scenario plans, window, seed, options). Output: ordered `SequencedRecord`s per sink,
provenance entries, world changes, evidence snapshots, and progress, through
`ISimulationOutput`.

**Acceptance tests.**

| ID | Test |
|---|---|
| M01-AT-1 | Same setup gives byte-identical canonical output on Windows x64, Linux x64, and macOS arm64 |
| M01-AT-2 | RNG and `DeterministicMath` golden vectors pass on all platforms |
| M01-AT-3 | Time-zone rules match the NodaTime oracle for every catalog zone, 2007–2040 |
| M01-AT-4 | Scheduler property tests: total order, tie-breaking by sequence, no item runs after `End` |
| M01-AT-5 | Back-pressure: a slow sink consumer bounds memory, and cancellation completes within 1 s |
| M01-AT-6 | Throughput meets the benchmark budget ([architecture §9.8](../architecture/01-architecture-overview.md#98-performance-and-memory-targets)) |

**Ownership.** AG-04 owns `Simulation`, `Behaviors`, `Observations`, and the telemetry and
evidence frameworks. AG-02 owns `Time`, `Randomness`, `Primitives`, `Text`, and
`Validation`. Platform handlers and sensors belong to M02. M01 owners may not add
platform-specific logic to the engine.

---

## M02 Event and scenario generator

**Responsibilities.** Platform behavior (action handlers for Windows/AD, Linux, network,
web, mail, and cloud), sensors and typed records for every source, native identifier
allocators, correlation invariants and validators, and scenario compilation and adversary
activities ([telemetry sources](telemetry-sources.md),
[event correlation](event-correlation.md), [scenario DSL](scenario-dsl.md)).

**Public contracts.** Platform action requests and handlers (`Veyra.Core.Platforms.*`),
`ISourceSchema`, `IRecordValidator`, typed record families, `IObservableKeyExtractor`,
`PivotRule`, `ICorrelationValidator`, `IScenarioCompiler`, `ScenarioPlan`, the activity
catalog, and `IActivity`.

**Dependencies.** Core. Scenario and profile DTOs come from Veyra.Content through compiled
Core types only.

**Inputs and outputs.** Input: compiled content (platform profiles, sensor profiles,
scenarios) and world state. Output: observations, records, expectation results, and
resolved answer-key data.

**Acceptance tests.**

| ID | Test |
|---|---|
| M02-AT-1 | Every record kind has golden samples and passes its structural validator |
| M02-AT-2 | Phase-relevant COR invariants hold on golden runs with zero errors |
| M02-AT-3 | Every built-in scenario passes `veyra scenario test` across its matrix |
| M02-AT-4 | Handler effect specifications (per platform spec) are covered by table-driven tests |
| M02-AT-5 | Each blocking VR item for a source is Verified before the source leaves preview |

**Ownership.** AG-05 Windows/AD, AG-06 Linux and network, AG-07 cloud, AG-08 scenarios and
activities. An agent may change only its own platform namespace and the sensors for its
sources. Shared observation types belong to AG-04 and change through a contract change
proposal.

---

## M03 Environment generator

**Responsibilities.** Builds a complete, coherent, validated world from a blueprint: people,
structure, directories, accounts, groups, entitlements, network, hosts, services,
software, data, history, misconfigurations, sensors, and the knowledge graph
([domain model §7](../architecture/03-domain-model.md#7-environment-generation-module-m03)).

**Public contracts.** `IWorldGenerator`, `WorldGenerationRequest`, `WorldGenerationResult`,
`WorldSnapshot`, `WorldChange` types, `EnvironmentBlueprint`, and the misconfiguration
catalog types.

**Dependencies.** Core. Datasets and catalogs come from compiled content.

**Inputs and outputs.** Input: blueprint, parameters, content catalog, seed, epoch. Output:
`WorldSnapshot` plus statistics and diagnostics. A JSON projection of the snapshot
(`world/world.json`) is written by Exporters.

**Acceptance tests.**

| ID | Test |
|---|---|
| M03-AT-1 | All DM invariants hold for 100 seeds × every built-in blueprint × size bands |
| M03-AT-2 | Stage independence: changing one stage's parameters leaves earlier stages' outputs identical |
| M03-AT-3 | Anti-repetition metrics AR-1, AR-3, and AR-8 pass |
| M03-AT-4 | Blueprint distinguishing features (domain model §7.2) are present, checked by blueprint-specific tests |
| M03-AT-5 | 1,000-employee world generates within 5 s on the reference machine |

**Ownership.** AG-03 owns `World` and `Environment`. AG-10 owns blueprint content. AG-03 may
not edit platform handlers.

---

## M04 Forensic evidence generator

**Responsibilities.** Evidence stores that accumulate host and service state from
observations, acquisition at a point in time, collection profiles, lazy content rendering
(documents, email, scripts, configuration files) from templates and grammars, and evidence
serialization ([export and run layout §5](export-and-run-layout.md#5-evidence)).

**Public contracts.** `IEvidenceStore`, `IEvidenceSink`, `EvidenceArtifact`,
`CollectionProfile`, `IContentRenderer` (template and grammar expansion), and evidence
writers in Exporters (`IEvidenceFormat`).

**Dependencies.** Core (stores, renderers). Exporters (formats). Content (templates,
grammars).

**Inputs and outputs.** Input: observation stream, knowledge graph, templates, acquisition
time, and collection profile. Output: evidence trees per host: file-system timelines (body
file, CSV), task XML, registry text, shell histories, LDIF, EML/mbox, and documents.

**Acceptance tests.**

| ID | Test |
|---|---|
| M04-AT-1 | COR-071, COR-080, COR-081, and COR-082 pass on golden runs |
| M04-AT-2 | Evidence for an adversary action (for example a scheduled task) appears consistently in telemetry, evidence, and the answer key |
| M04-AT-3 | Anti-repetition metrics AR-2 to AR-5 pass for rendered documents and email |
| M04-AT-4 | Safety scan passes for all rendered artifacts (NC-1 to NC-7) |
| M04-AT-5 | Unrendered files cost no content generation time (lazy rendering verified by benchmark) |

**Ownership.** AG-18 owns `Evidence.*` stores, renderers, and evidence formats. Templates are
AG-10 content. AG-18 may not change telemetry sensors.

---

## M05 Export system

**Responsibilities.** The canonical dataset writer and reader, export formats and profiles,
partitioning, rotation naming, bundles, and digests
([export and run layout](export-and-run-layout.md)).

**Public contracts.** `IExportFormat`, `IExportWriter`, `ICanonicalDatasetWriter`,
`ICanonicalDatasetReader`, `CanonicalRecord`, `ExportProfile`, `IBundleWriter`, and the
`IOutputStore` port.

**Dependencies.** Core. Sep (CSV). `System.Text.Json` source generation. No file system
access: Infrastructure supplies streams.

**Inputs and outputs.** Input: `SequencedRecord` stream or canonical files. Output: native
and canonical files, bundles, and digests.

**Acceptance tests.** EX-AT-01 to EX-AT-07 ([export and run layout §11](export-and-run-layout.md#11-acceptance-tests)).

**Ownership.** AG-11. Format details for a source family are agreed with that family's
platform owner, who owns the source schema.

---

## M06 CLI

**Responsibilities.** Native AOT command-line host: command tree, parsing, help,
completions, human and JSON output, progress, prompts, exit codes, and Ctrl+C handling
([CLI command structure](../architecture/05-cli-command-structure.md)).

**Public contracts.** Commands, options, exit codes, and the `veyra.cli/1` JSON output
schema are the CLI's public contract. There are no .NET public types.

**Dependencies.** Application, Infrastructure (composition helper), System.CommandLine,
Spectre.Console.

**Inputs and outputs.** Input: arguments, environment variables, standard input for prompts.
Output: standard output (results), standard error (progress, diagnostics), exit codes.

**Acceptance tests.**

| ID | Test |
|---|---|
| M06-AT-1 | `dotnet publish` with Native AOT produces zero trim and AOT warnings on every target RID |
| M06-AT-2 | Help output snapshots for every command |
| M06-AT-3 | JSON output validates against the published `veyra.cli/1` schemas |
| M06-AT-4 | Exit codes match the specification for success, usage, validation, not found, and cancellation |
| M06-AT-5 | `veyra --version` cold start ≤ 60 ms on the reference machine |
| M06-AT-6 | End-to-end: generate → export → validate the Phase 1 slice through the published executable |

**Ownership.** AG-14. The CLI contains no business rules. Missing capabilities are requested
from AG-12.

---

## M07 Desktop GUI

**Responsibilities.** Avalonia application shell, navigation, design system, generation
wizard, run history, compare, content browser, settings, the job center, and host views for
M08–M10 ([GUI information architecture](../architecture/06-gui-information-architecture.md)).

**Public contracts.** None for other projects. Internal contracts: view models,
navigation routes, design tokens, and control styles.

**Dependencies.** Application, Infrastructure, Avalonia, Semi.Avalonia, Ursa, Dock.Avalonia,
AvaloniaEdit, ScottPlot.Avalonia, CommunityToolkit.Mvvm.

**Inputs and outputs.** User interaction in. Application service calls out.

**Acceptance tests.**

| ID | Test |
|---|---|
| M07-AT-1 | Headless UI tests cover navigation to every screen and the generation flow |
| M07-AT-2 | UI thread is never blocked for more than 50 ms during generation (instrumented test) |
| M07-AT-3 | Accessibility checks: automation names on all interactive elements, keyboard reachability, contrast tokens meet WCAG 2.2 AA |
| M07-AT-4 | Visual snapshot tests of key screens in light and dark themes |
| M07-AT-5 | Compiled bindings everywhere. A build check fails on reflection bindings |

**Ownership.** AG-15 owns the shell, design system, and the screens listed above. AG-16 owns
the Workbench and Learn features inside the shell.

---

## M08 Analysis workbench

**Responsibilities.** Builds and queries the per-run SQLite index. Provides search, filtering,
a timeline, a record inspector with the native view, pivots on observable keys, detections
(scenario and user-defined), bookmarks, and notes. In instructor mode, it overlays labels and
provenance.

**Public contracts.** `IWorkbenchService`, `WorkbenchQuery` (structured), the query text
grammar (below), `RecordView`, `PivotResult`, `DetectionDefinition` (shared with the scenario
DSL), and `Bookmark`.

**Query text grammar (v1).**

```
query      := clause ( ws ( "AND" ws | "OR" ws )? clause )*
clause     := "NOT"? ( fieldTest | text | "(" query ")" )
fieldTest  := field ( ":" | ":>" | ":>=" | ":<" | ":<=" ) value
field      := allow-listed field name, for example source, host, event, LogonType, IpAddress, user, process
value      := quoted string | bare token, with * wildcard at the end only
text       := quoted string | bare token          // full-text search over indexed text
time       := "time:" instant ".." instant         // also set by the UI time picker
```

Queries compile to parameterized SQL over allow-listed columns. User text never becomes SQL
([architecture §9.7](../architecture/01-architecture-overview.md#97-security-of-the-tool-itself)).
Aggregations (group by, count, distinct count, windows) use the structured
`DetectionDefinition` model in the UI and CLI.

**Dependencies.** Application (service), Infrastructure (SQLite index implementation),
Core (observable key extractors, pivot rules), GUI (views).

**Inputs and outputs.** Input: canonical dataset, provenance (instructor mode only). Output:
`index/workbench.db`, query results, and exported selections (CSV, JSON lines).

**Acceptance tests.**

| ID | Test |
|---|---|
| M08-AT-1 | Indexing a 7-day small-business run completes within the budget, and the index rebuild is deterministic in content |
| M08-AT-2 | Query parser fuzzing: no crash and no SQL constructed from user text |
| M08-AT-3 | Pivots in learner mode use observable keys only. Results equal the pivot rules' ground-truth joins (EC-AT-03) |
| M08-AT-4 | First page of results in ≤ 300 ms for indexed queries on a 10-million-record index |
| M08-AT-5 | Scenario detections produce the expected hits |

**Ownership.** AG-16 owns the service, query language, and views. AG-13 owns the SQLite
schema and implementation details behind the port.

---

## M09 Study and challenge modules

**Responsibilities.** Challenges built from a run plus a question set: modes (guided,
challenge), answer checking per question type, hints and scoring, progress persistence,
results and explanations, and integration with the workbench ("use this record as the
answer").

**Public contracts.** `IChallengeService`, `ChallengeSession`, `QuestionView`, `AnswerSubmission`,
`AnswerCheckResult`, `ChallengeResult`, and the answer types: `ipAddress`, `integer`,
`account`, `recordSelection`, `singleChoice`, `multipleChoice`, `misconfiguration`,
`timestamp` (with tolerance), `ordering`, `text` (normalized match).

**Dependencies.** Application, Core (resolved answer keys), Content (question sets),
Infrastructure (progress in `catalog.db`), GUI.

**Inputs and outputs.** Input: run, `learner/questions.json`, and `instructor/answer-key.json`
(read by the service and never sent to the UI before submission in challenge mode). Output:
answer checks, scores, and results reports (Markdown, JSON).

**Acceptance tests.**

| ID | Test |
|---|---|
| M09-AT-1 | Table-driven answer checking for every answer type, including accepted name forms for accounts |
| M09-AT-2 | In challenge mode, the UI process never receives answer-key values before submission (verified at the service boundary) |
| M09-AT-3 | Progress survives application restarts |
| M09-AT-4 | Hint costs and scoring follow the question set |

**Ownership.** AG-16.

---

## M10 Event replay

**Responsibilities.** Streams a run's records to user-configured targets as if they were
happening now or at a chosen time: source and time-range selection, pacing (real time,
accelerated, maximum rate, step), timestamp rebasing that re-renders native timestamps
while preserving relative timing and per-host skew, and pause, resume, seek, and loop. It
also enforces safety limits on targets.

**Public contracts.** `IReplayService`, `ReplaySessionOptions`, `ReplayStatus`, and the
`IReplayTarget` family (`FileTarget`, `StdoutTarget`, `SyslogTarget` over UDP, TCP, or TLS with
RFC 3164 or RFC 5424 framing, `HttpTarget` with JSON batch presets for common event-collector
APIs).

```csharp
namespace Veyra.Replay;

/// <summary>A destination for replayed records.</summary>
public interface IReplayTarget : IAsyncDisposable
{
    /// <summary>Human-readable description for status displays (no secrets).</summary>
    string Describe();

    /// <summary>Sends one batch of rendered records. Returns the number accepted.</summary>
    ValueTask<int> SendAsync(ReadOnlyMemory<RenderedRecord> batch, CancellationToken cancellationToken);
}

/// <summary>Replay pacing.</summary>
public sealed record ReplayPacing(ReplayPacingMode Mode, double SpeedFactor, int MaxRecordsPerSecond);

/// <summary>How recorded timestamps are shifted.</summary>
public sealed record ReplayRebase(ReplayRebaseMode Mode, DateTimeOffset? Anchor);   // None, Now, Anchor
```

**Safety rules.**

- Targets are opt-in and configured by the user. No default network target exists.
- Destinations outside loopback and private ranges require `--allow-public-target` in the CLI
  or an explicit confirmation in the GUI.
- TLS certificate validation is on by default. Disabling it requires an explicit option and
  shows a warning.
- Credentials for targets come from environment variables or the OS credential store. They are
  never written to `settings.json` or logs.
- A rate ceiling is always in effect (default 50,000 records per second).
- Replay never writes into the host's real Windows event logs or system journal.

**Dependencies.** Core, Exporters (formatters for re-rendering with rebased timestamps),
Application (session management), Infrastructure (sockets, files, credential store).

**Inputs and outputs.** Input: canonical dataset and session options. Output: records in native
formats to targets, plus status (sent, failed, current simulated time, rate).

**Acceptance tests.**

| ID | Test |
|---|---|
| M10-AT-1 | Rebasing preserves inter-record intervals and per-host skew exactly (property test) |
| M10-AT-2 | Syslog framing conformance (RFC 5424 and RFC 3164, octet counting over TCP) against an in-process test listener |
| M10-AT-3 | Pacing accuracy: real-time replay stays within ±50 ms of schedule over 10 minutes |
| M10-AT-4 | Public-target guard and TLS validation behavior |
| M10-AT-5 | Pause, resume, seek, and loop produce the documented ordering |

**Ownership.** AG-17. Formatters are reused from AG-11 and not forked.

---

## M11 Run history and comparison

**Responsibilities.** Run catalog (list, search, tags, notes, delete, reindex, verify,
regenerate from lock) and comparison of two runs: specification diff, content lock diff,
statistics and per-source volume diff, scenario expectation diff, validation diff, and record
alignment by `CausalPath` ([event correlation §3.4](event-correlation.md#34-cross-run-alignment)).

**Public contracts.** `IRunCatalogService`, `IComparisonService`, `RunSummary`, `RunDetails`,
and `RunComparison` (with `SpecDiff`, `LockDiff`, `VolumeDiff`, `AlignmentStats`,
`ExpectationDiff`, `ValidationDiff`).

**Dependencies.** Application, Exporters (canonical reader), Infrastructure (catalog
database, run store).

**Inputs and outputs.** Input: run folders and the catalog. Output: catalog entries and
comparison reports (text, JSON, Markdown).

**Acceptance tests.**

| ID | Test |
|---|---|
| M11-AT-1 | Reindex from run folders restores the catalog |
| M11-AT-2 | `verify` detects any modified byte in canonical files |
| M11-AT-3 | `regenerate` from lock reproduces the canonical digest |
| M11-AT-4 | Comparison of runs differing in one parameter reports the expected diffs and ≥ 99% alignment for unaffected actors (EC-AT-07) |
| M11-AT-5 | Deleting a run requires confirmation and removes only that run's folder and catalog entry |

**Ownership.** AG-12 (services). AG-13 (catalog implementation). AG-15 (GUI screens).
AG-14 (CLI commands).
