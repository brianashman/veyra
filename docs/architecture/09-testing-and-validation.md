# Testing and Validation Strategy

| | |
|---|---|
| Status | Proposed |
| Deliverable | 13. Testing and validation strategy |
| Owners | AG-19 Quality & Realism Lab (strategy, realism verification, safety tests, snapshot helper). AG-01 Platform & Build (CI, AOT pipeline). Every agent owns the tests for its own modules |
| Decisions | [ADR-0018](../adr/0018-test-stack.md), [ADR-0006](../adr/0006-deterministic-generation.md), [ADR-0022](../adr/0022-synthetic-data-policy.md) |

---

## 1. Goals

Testing in Veyra must prove, with evidence:

| Goal | Primary evidence |
|---|---|
| **Realism**: each source's records match the real format and plausible behavior | Structural validators, golden samples tied to verification items, distribution checks, expert review (§5) |
| **Correlation**: one action produces consistent artifacts across sources | Invariants COR-001 to COR-092 on every fixture run (§4.3) |
| **Determinism**: identical inputs give byte-identical outputs everywhere | Cross-platform digest matrix, AOT/JIT parity (§6) |
| **Safety**: everything stays synthetic and without capability | Safety lint tests and output scans (§4.8) |
| **Contracts**: modules interact only through documented contracts | Architecture tests, public API files (§4.1) |
| **Experience**: the CLI and GUI behave as specified and are accessible | CLI and headless GUI tests, manual accessibility passes (§4.9, §4.10) |
| **Performance**: targets in [architecture §9.8](01-architecture-overview.md#98-performance-and-memory-targets) | Benchmarks and macro measurements (§7) |
| **Portability**: the CLI ships as Native AOT | AOT gate and smoke suite (§4.11) |

The quality attribute scenarios QA-1 to QA-8 in
[architecture §2.2](01-architecture-overview.md#22-quality-attribute-scenarios) are each covered
by at least one automated check below, except the expert-review part of QA-1.

## 2. Test portfolio

| Layer | Scope | Runs | Owner |
|---|---|---|---|
| Architecture | References, layering, banned members, project policy | Every pull request | AG-01 |
| Unit and property | Pure functions and components | Every pull request | Module owner |
| Invariant and correlation | Fixture runs validated end to end | Every pull request (small fixtures), nightly (medium) | AG-04 with platform agents |
| Snapshot and golden | Native formats, CLI output, compiled plans, automation trees | Every pull request | Format or feature owner |
| Determinism | Digests across runs, threads, operating systems, JIT and AOT | Every pull request (smoke), nightly (matrix) | AG-02 with AG-19 |
| Realism | Validation reports, distributions, anti-repetition, expert review | Nightly and per release | AG-19 |
| Content and scenario | Pack validation, scenario test matrices | Every pull request | AG-09, AG-08, AG-10 |
| Safety | Lint rules, output scans, replay guards | Every pull request | AG-19 |
| CLI | Command tree, output streams, exit codes | Every pull request | AG-14 |
| GUI | Headless rendering, automation, keyboard, spoiler scan | Every pull request; visual snapshots nightly | AG-15, AG-16 |
| AOT smoke | Published binary on three runtime identifiers | Pull requests that touch the CLI closure; nightly | AG-01 |
| Fuzz | YAML front end, query parser, archives, templates | Nightly, time-boxed | AG-09, AG-16, AG-19 |
| Performance | Micro and macro benchmarks | Nightly on a dedicated runner | AG-04, AG-11, AG-13 |

## 3. Organization

- **One test project**, `tests/Veyra.Tests` (an executable, xunit.v3 on Microsoft.Testing.Platform),
  with folders mirroring the source projects plus cross-cutting folders: `Architecture/`,
  `Determinism/`, `Realism/`, `Safety/`, `Aot/`, `Fuzz/`, and `TestInfrastructure/` (the snapshot
  helper and generators). Folder owners are listed in
  [agent ownership §2.1](10-agent-ownership.md#21-folder-conventions-inside-shared-projects).
- **Traits** classify tests: `Category` = `Unit`, `Property`, `Invariant`, `Snapshot`,
  `Determinism`, `Realism`, `Safety`, `Cli`, `Gui`, `Aot`, `Fuzz`, and `Speed` = `Fast` or `Slow`.
  CI selects by trait.
- **Fixtures** live in `tests/fixtures/`:
  - run specifications (`specs/`);
  - test content packs (`packs/`), including deliberately invalid ones;
  - structure fixtures from reference captures (`reference/`, reduced to structure per E2).
- **Rules for all tests:**
  - no wall clock and no unseeded randomness;
  - every generated case reports its seed;
  - no network access except loopback replay targets started by the test itself;
  - generated scripts and documents are never executed or opened (NC-9);
  - tests set the telemetry opt-out variables (TEL-1).

## 4. Test types

### 4.1 Architecture tests

| Test | Checks |
|---|---|
| `ProjectReferences` | Every `.csproj` against the reference matrix ([solution dependencies §2](02-solution-dependencies.md#2-allowed-project-references)) |
| `AssemblyReferences` | Core's IL references only framework assemblies; Content and Exporters only Core and their listed packages (read with `System.Reflection.Metadata`) |
| `CoreLayering` | The namespace levels and rules in [solution dependencies §6](02-solution-dependencies.md#6-layering-inside-veyracore): same or lower level only, no sibling-platform references, sensors (`Telemetry.*`) never reference `Platforms.*`, and nothing below level 7 references `Scenarios` |
| `BannedMembers` | IL scan for banned members in deterministic projects and Core, as defense in depth for the analyzers |
| `ProjectPolicy` | No `NoWarn`, `TreatWarningsAsErrors`, or `AnalysisLevel` overrides in project files ([ADR-0024](../adr/0024-analyzer-policy.md)). Core references no package other than build-time analyzers marked `PrivateAssets="all"` |
| `ExplicitRegistries` | Every action, observation, and sensor type in Core, every export format, and every content kind appears in its explicit static registry ([ADR-0004](../adr/0004-core-isolation.md)). No registry is filled by attribute discovery or assembly scanning |

### 4.2 Unit and property tests

| Area | Tests |
|---|---|
| Random streams | Golden vectors for key derivation (SHA-256 path encoding) and xoshiro256** output for fixed keys. Independence: adding a path segment elsewhere never changes an existing stream |
| `DeterministicMath` | Bit-identical golden values on all platforms. Accuracy within 2 ulp against high-precision reference values on sampled domains, including edge cases (subnormals, ±0, ±∞, NaN) |
| Distributions | Golden draws for fixed seeds. Statistical goodness of fit (chi-square or Kolmogorov–Smirnov) with fixed seeds and fixed thresholds, so results never flake |
| Time zones | Every catalog zone against NodaTime's tzdb for every transition from 2007 to 2040 ([ADR-0007](../adr/0007-embedded-time-zone-rules.md)). Gap and overlap resolution properties |
| Host clocks | Skew and drift stay within profile bounds. Corrections produce the documented events. Recorded time is monotonic where the source guarantees it |
| Scheduler | Ordering by `(Ticks, Sequence)`. Lazy planning never schedules into the past. Cancellation semantics |
| Identifiers | Format and parse round trips (`r-…`, `act-…`, SIDs, LUIDs, GUIDs). Allocators never collide within scope |
| Templates and grammars | Substitution, formatter outputs, escaping per target format |
| YAML profile | Each profile violation and limit (aliases, tags, depth, size) produces the documented VY10xx diagnostic with position |

**Property tests** use handwritten generators over `DeterministicRandom` with simple shrinking
(halving collections, minimizing integers). Each failure prints the seed and the shrunk case.
CsCheck may replace the generators later ([dependency evaluation §5](07-dependency-evaluation.md#5-deferred)).

### 4.3 Invariant and correlation tests

- Each fixture spec is generated, and the full validation stage runs: schema (VY4xxx),
  correlation (COR-001 to COR-092), pivots, scenario expectations, realism, and safety.
  The test asserts zero errors and the exact expected warnings.
- Pivot rules marked Complete must reach recall 1.0 and precision of at least 0.999 against
  ground-truth joins (EC-AT-03).
- Scenario expectations: every detection opportunity fires when the posture records the needed
  sources. Expectations that the posture cannot record are reported as "not observable", never
  as passes.

### 4.4 Snapshot and golden tests

The in-house snapshot helper ([ADR-0018](../adr/0018-test-stack.md)):

- compares output with `<TestName>.verified.<ext>` next to the test;
- on mismatch, writes `<TestName>.received.<ext>` (ignored by git) and fails with a unified diff
  of the first differing lines;
- accepts new output only when `VEYRA_ACCEPT_SNAPSHOTS=1` is set, and never in CI;
- compares bytes exactly, because line endings are part of each format. Snapshots of formats
  whose specification uses CRLF (for example email) are named `<TestName>.verified.crlf.<ext>`,
  which `.gitattributes` excludes from line-ending normalization. All other snapshots are stored
  with LF.

Golden snapshots exist for:

| Subject | Granularity |
|---|---|
| Native formats | Every supported event ID and version, Zeek log, syslog message family, firewall line type, and evidence format, each tied to its verification item |
| Canonical records | One record per source family and event kind |
| Compiled scenario plans | Each built-in scenario with fixed parameters |
| CLI | Help for every command, JSON output schemas, plain-text renderings |
| GUI | Automation trees per route; visual snapshots of key screens |

A snapshot change in a pull request is reviewed like code. A change to a native-format
snapshot needs a reference to the verification evidence that justifies it.

### 4.5 Determinism tests

Pull-request smoke tests: generate the small fixture twice in separate processes and compare
canonical digests with each other and with the golden digest. The full procedure is in §6.

### 4.6 Realism tests

Automated parts (each run's validation report, checked against thresholds in CI):

- structural validation of every record against its template (VY4xxx);
- internal-consistency rules per source;
- distribution checks against sensor-profile targets (volumes, mixes, timing, business hours);
- anti-repetition metrics AR-1 to AR-8 against their thresholds;
- golden samples compared with structure fixtures from reference captures.

The manual parts are described in §5.

### 4.7 Content and scenario tests

- Validation of every built-in pack and every invalid test pack (expected diagnostics, with
  positions).
- Each scenario's own `tests` section runs through `veyra scenario test`: parameter matrices,
  expected detections, and expected answer-key values.
- Benign twins produce the similar-looking signals they are designed to produce, and their answer
  keys classify them as benign.
- Learner bundles contain no instructor files, labels, provenance, or Veyra fields (COR-092,
  EX-AT-04).

### 4.8 Safety tests

- Positive and negative cases for every lint rule VY1501 to VY1517.
- An output scan over golden runs: every IP address, domain, ASN, phone number, and identifier
  falls inside the reserved namespaces or the allowed platform-intrinsic list.
- Magic-byte and decoded-blob scans of all generated files and assets (NC-1, VY1505).
- Replay guards: a public target without `--allow-public-target` is refused with exit code 5.
  TLS validation is on by default. The rate ceiling is enforced.

### 4.9 CLI tests

Command-tree snapshot (CLI-AT-1). Standard output carries only the JSON document under
`--output json` (CLI-AT-2). `--no-input` never blocks (CLI-AT-3). Markup in content renders
literally (CLI-AT-4). Option precedence (CLI-AT-5). Exit codes for each error class. These run
in process against the command tree, and again against the published AOT binary in §4.11.

### 4.10 GUI headless tests

Avalonia.Headless through `HeadlessUnitTestSession`:

- every route renders in light, dark, and high-contrast themes with no binding errors (GUI-AT-1);
- the learner-mode spoiler scan of automation trees (GUI-AT-2);
- dock layout round trip (GUI-AT-3) and job cancellation (GUI-AT-4);
- keyboard navigation scripts per flow and shortcut coverage (GUI-AT-5);
- token contrast checks computed from theme resources.

Visual snapshots run on one pinned CI image with embedded fonts, so font rendering differences
between operating systems cannot cause failures. Screen-reader passes are manual, per release
([GUI §9](06-gui-information-architecture.md#9-accessibility)).

### 4.11 Native AOT smoke tests

See the [AOT report §5](08-native-aot-compatibility.md#5-verification). The suite starts the
published `veyra` binary as a separate process on each runtime identifier and checks
`version`, `doctor --output json`, `content validate`, and a small fixed-seed `generate` whose
digests must equal the JIT build's.

### 4.12 Fuzz tests

An in-house mutation fuzzer driven by `DeterministicRandom` targets the YAML front end, the
workbench query parser, pack archive extraction, and the template engine. Corpora are checked
in. Nightly runs are time-boxed per target, and any crash, hang beyond the limit, or memory
growth beyond the limit becomes a regression test with its seed.

## 5. Realism verification process

Format facts are verified with the levels **E1 to E5** in
[telemetry sources §2.4](../specifications/telemetry-sources.md#24-verification-methodology),
and every unverified fact is tracked in the
[realism verification register](../specifications/telemetry-sources.md#10-realism-verification-register)
(VR items).

| Step | Activity | Output |
|---|---|---|
| 1 | The source owner implements the schema from E1 or E3 evidence and opens or updates VR items for every fact not yet confirmed | Source schema, VR entries |
| 2 | AG-19 performs E2 reference captures on team-owned reference systems and reduces them to structure | Structure fixtures |
| 3 | Golden samples are compared with structure fixtures, and differences are resolved in the schema or recorded as VR findings | Updated templates |
| 4 | Distribution and behavior checks run on medium fixtures against sensor-profile targets | Realism report |
| 5 | Expert review: an experienced analyst samples 200 records per source and walks the scenario pivots with a rubric (QA-1) | Signed review record |
| 6 | Release: E5 parser conformance in a manual lab check | Conformance checklist |

**VR lifecycle:** `Open` → `In verification` → `Verified` (with evidence level and reference) or
`Changed` (the specification was corrected). A source can be labeled "verified" in user-facing
documentation only when none of its VR items that affect emitted fields are `Open`. Sources with
open items ship labeled **preview**.

**Evidence handling:** no raw third-party logs, malware, or licensed corpora are committed.
Reference systems are operated manually by AG-19. Veyra and its CI never download or run
reference tooling automatically.

## 6. Determinism verification

**Fixtures:**

| Fixture | Content |
|---|---|
| D-S | Small business, 1 day after warm-up, baseline posture, no scenario |
| D-M | Small business, 7 days, the Phase 1 scenario, verbose posture |
| D-X | One fixture per built-in scenario at default parameters (grows by phase) |

**Matrix (nightly):** Windows x64, Linux x64, and macOS arm64, each with the JIT Release build and
the AOT-published CLI. Every combination must produce the golden canonical digest.

**Environment perturbation:** the test process varies inputs that must not matter:

- current culture (`tr-TR`, `de-DE`, `ja-JP`) and the `TZ` variable;
- working directory and data-directory path;
- thread count of pipeline stages (1 and the processor count);
- process restarts between generation and export.

**GeneratorEpoch guard:** when a golden digest changes, CI fails unless the same change increments
`GeneratorEpoch` and updates the golden digests, with the reason in the commit message.

**Triage:** `veyra compare` with the alignment section locates the first divergent record by
causal path, which usually identifies the responsible stream or ordering rule.

## 7. Performance testing

**Micro-benchmarks** (BenchmarkDotNet, Veyra.Benchmarks):

- the scheduler, random streams, and distributions;
- routing, the sensor render path, and canonical writing;
- each export format, index building, and query compilation.

**Macro measurements:**

| Metric | Target (reference machine) | Source |
|---|---|---|
| Engine throughput | ≥ 300,000 observations/s | [Architecture §9.8](01-architecture-overview.md#98-performance-and-memory-targets) |
| End-to-end records written | ≥ 150,000 records/s | Architecture §9.8 |
| Peak working set | ≤ 1.5 GB for any run length | Architecture §9.8, QA-3 |
| World generation, 1,000 employees | ≤ 5 s | Architecture §9.8 |
| CLI cold start (AOT) | ≤ 60 ms | Architecture §9.8 |
| Workbench first page | ≤ 300 ms on a 10-million-record index | M08-AT-4 |
| GUI start to interactive Home | ≤ 2.5 s | [GUI §10](06-gui-information-architecture.md#10-performance-budgets) |
| GUI progress visible / cancellation | ≤ 250 ms / ≤ 1 s | QA-4 |

**Protocol:** nightly on a dedicated, pinned runner. Baselines are stored per release. A
regression beyond 10% with statistical significance (BenchmarkDotNet's comparison) fails the
nightly job and opens an issue. Targets become pass/fail gates at the end of Phase 1. Before
that they are tracked only.

## 8. Continuous integration

| Pipeline | Contents |
|---|---|
| **Pull request** | Restore in locked mode with NuGet audit. Build with warnings as errors (Windows, Linux). Architecture, unit, property, invariant, snapshot, CLI, GUI headless, content, scenario, and safety tests. Determinism smoke on three operating systems. AOT publish and smoke when the CLI closure or `Directory.*.props` changes. Documentation link and anchor check. Schema freshness check |
| **Nightly** | Full determinism matrix (3 operating systems × JIT and AOT). Medium-fixture realism reports. Fuzzing. Benchmarks. GUI visual snapshots. AOT publish on all runtime identifiers |
| **Release** | Everything above, plus third-party notices generation and review, the VR register check, expert realism review, manual screen-reader passes, and E5 conformance |

All pipelines set the telemetry opt-out variables (TEL-1). Outbound network access is limited to
the NuGet feed (TEL-3). Validation reports, digests, and benchmark results are kept as build
artifacts.

## 9. Validation inside the product

Every run's validation stage writes reports to `validation/` in the run folder:
`schema.json`, `correlation.json`, `pivots.json`, `scenario.json`, `realism.json`, and
`safety.json` ([export and run layout §2](../specifications/export-and-run-layout.md#2-run-directory)).
The same validators run in tests and in the product, so a user can see exactly the evidence CI
uses. `veyra validate <run>` re-runs them.

## 10. Exit criteria

Phase exit criteria and release acceptance are defined in the
[acceptance criteria](../roadmap/acceptance-criteria.md). This document defines how each
criterion is measured.
