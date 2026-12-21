# Agent Ownership Boundaries

| | |
|---|---|
| Status | Proposed |
| Deliverable | 15. Agent ownership boundaries |
| Owner | Project owner (roster and decision rights). AG-01 Platform & Build enforces ownership in CI |
| Related | [Solution dependencies](02-solution-dependencies.md), [module specifications](../specifications/module-specifications.md), [roadmap](../roadmap/roadmap.md), [acceptance criteria](../roadmap/acceptance-criteria.md) |

---

## 1. Principles

1. **One owner per artifact.** Every project, namespace, folder, schema, diagnostic range, and
   specification has exactly one owning agent. Other agents may be required reviewers.
2. **Boundaries follow the code structure.** Ownership follows project and namespace boundaries
   ([solution dependencies §2](02-solution-dependencies.md#2-allowed-project-references) and
   [§6](02-solution-dependencies.md#6-layering-inside-veyracore)), so architecture tests enforce
   most boundaries mechanically.
3. **Contracts first.** Agents interact only through contracts that are written in the
   specifications and tracked in public API files. No agent depends on another agent's internals.
4. **Specifications are normative.** When code and a specification disagree, the code is wrong
   until a contract change (§5) says otherwise.
5. **No placeholder product code.** Consumers develop against contracts, using test doubles that
   live under `tests/`. Unfinished features stay out of the build. Code that pretends to work is
   never merged.
6. **Agents** are human teams or AI coding agents. The same rules apply to both.

## 2. Agent roster

| ID | Agent | Mission | Owns in `src/` | Owns elsewhere |
|---|---|---|---|---|
| AG-01 | Platform & Build | Build policy, CI, dependency closure, Native AOT, release packaging | `Veyra.slnx` | `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `.gitattributes`, `.gitignore`, `eng/**`, CI workflows, `README.md`, `THIRD-PARTY-NOTICES.txt`, `tests/Veyra.Tests/Architecture/`, `tests/Veyra.Tests/Aot/`, docs 02, 07, 08, and `docs/architecture/aot-evidence/` |
| AG-02 | Foundations | Primitives, simulation time, time zones, randomness, deterministic math, templating primitives, diagnostics | `Veyra.Core.Primitives`, `.Time`, `.Randomness`, `.Text`, `.Validation` | `TimeZoneCatalog` content, determinism rules D-1 to D-10 ([simulation engine §10](04-simulation-engine.md#10-determinism-contract)), [ADR-0006](../adr/0006-deterministic-generation.md), [ADR-0007](../adr/0007-embedded-time-zone-rules.md) |
| AG-03 | World & Environment | World model and world generation from blueprints | `Veyra.Core.World`, `.Environment` | [Domain model](03-domain-model.md), blueprint and misconfiguration semantics |
| AG-04 | Simulation Engine | Engine, scheduler, action framework, behaviors, observations, and the sensor, evidence, and correlation frameworks | `Veyra.Core.Simulation`, `.Behaviors`, `.Observations`, `.Correlation`, `.Telemetry` (framework types only), `.Evidence` (framework types only) | [Simulation engine](04-simulation-engine.md), [event correlation](../specifications/event-correlation.md), behavior-profile semantics |
| AG-05 | Windows/AD | Windows and Active Directory behavior and telemetry | `Veyra.Core.Platforms.Windows`, `.Telemetry.Windows`, `.Telemetry.Endpoint` | Windows platform and sensor profiles, [telemetry sources §3 to §6](../specifications/telemetry-sources.md#3-windows-security-windowssecurity) and §8.5, `docs/specifications/platforms/windows-*.md` |
| AG-06 | Linux & network | The shared network model, plus Linux, network, proxy, web server, and mail-flow behavior and telemetry | `Veyra.Core.Platforms.Network`, `.Platforms.Linux`, `.Platforms.Web`, `.Platforms.Mail`, `.Telemetry.Linux`, `.Telemetry.Network`, `.Telemetry.Web`, `.Telemetry.Mail` | Linux and network profiles, [telemetry sources §7 to §8.4](../specifications/telemetry-sources.md#7-linux-linuxauth-phase-2-linuxauditd-phase-3), `docs/specifications/platforms/linux-*.md` and `network-*.md` |
| AG-07 | Cloud | Cloud and SaaS tenant behavior and telemetry | `Veyra.Core.Platforms.Cloud`, `.Telemetry.Cloud` | Cloud profiles, [telemetry sources §9](../specifications/telemetry-sources.md#9-cloud-and-saas-sources-phase-4), `docs/specifications/platforms/cloud-*.md` |
| AG-08 | Scenarios | Scenario semantics, compiler, adversary activities, expectations, detections, answer keys | `Veyra.Core.Scenarios` | [Scenario DSL](../specifications/scenario-dsl.md), `AttackCatalog` and `ActivityProfile` content |
| AG-09 | Content System | Pack format, YAML front end, DTOs, loader, limits, validation and lint engines, schema export, compiler framework | `Veyra.Content`, `Veyra.Core.Definitions` (shared definition infrastructure), `Veyra.Application/Content/` | [Content packs](../specifications/content-packs.md), `schemas/` (generated) |
| AG-10 | Content Authoring | The built-in `veyra.core` pack | none | `content/packs/veyra.core/**`, shared with the kind owners in [content packs §5](../specifications/content-packs.md#5-content-kinds) |
| AG-11 | Exporters | Canonical dataset, export formats and profiles, bundles, digests, native serializers | `Veyra.Exporters` | [Export and run layout §3, §4, §6](../specifications/export-and-run-layout.md#3-canonical-dataset-vcd1) |
| AG-12 | Application Services | Service facade, jobs, run lifecycle, validation stage, settings, environment diagnostics | `Veyra.Application` except the folders owned by AG-09, AG-16, and AG-17 | [Module specifications §0](../specifications/module-specifications.md#0-application-service-facade-shared-by-cli-and-gui), `run.json` and `spec.json` ([export and run layout §7, §8](../specifications/export-and-run-layout.md#7-run-manifest-runjson)) |
| AG-13 | Infrastructure | File-system and SQLite adapters, run catalog, workbench index storage, logging, composition | `Veyra.Infrastructure`, including `AddVeyra` | Data directory and databases ([export and run layout §1, §9](../specifications/export-and-run-layout.md#1-data-directory)), migrations, ADR-0012 to ADR-0014 |
| AG-14 | CLI | Command tree, parsing, rendering, CLI JSON output | `Veyra.Cli` | [CLI command structure](05-cli-command-structure.md), `veyra.cli/1` and `veyra.progress/1` schemas, exit codes |
| AG-15 | GUI shell and design system | Shell, navigation, design system, general screens, job center, host views | `Veyra.Gui` except `Features/Workbench/` and `Features/Learn/` | [GUI information architecture](06-gui-information-architecture.md) except the Workbench and Learn screens, themes, icons, fonts |
| AG-16 | Workbench and Learn | Analysis workbench, study and challenge modes | `Veyra.Application/Workbench/`, `Veyra.Application/Learn/`, `Veyra.Gui/Features/Workbench/`, `Veyra.Gui/Features/Learn/` | M08 and M09 in the module specifications, the workbench query grammar |
| AG-17 | Replay | Replay targets, pacing, rebasing, safety guards | `Veyra.Replay`, `Veyra.Application/Replay/` | M10 in the module specifications |
| AG-18 | Evidence | Evidence stores, collection profiles, renderers, evidence formats | `Veyra.Core.Evidence.*` (below the framework) | [Export and run layout §5](../specifications/export-and-run-layout.md#5-evidence), `TemplateSet` and `Grammar` semantics |
| AG-19 | Quality & Realism Lab | Realism verification, safety policy, test infrastructure, validation reporting, fuzzing, benchmark harness | none | `tests/Veyra.Tests/TestInfrastructure/`, `Realism/`, `Safety/`, `Fuzz/`, `tests/fixtures/reference/`, `reference/**`, `benchmarks/Veyra.Benchmarks/` (harness), the VR register, the [synthetic data policy](../specifications/synthetic-data-policy.md), [testing and validation](09-testing-and-validation.md), the realism review rubric |

**Assignments made by this document.** No earlier document assigned `Platforms.Web`,
`Platforms.Mail`, or the `endpoint.ecs` sensor. They are assigned above:

- Web servers, proxies, and mail flow go to AG-06. AG-05 is a required reviewer for IIS and for
  Microsoft-hosted mail.
- `endpoint.ecs` goes to AG-05. AG-06 is a required reviewer for Linux host events.
- Sensor namespaces follow the pattern `Veyra.Core.Telemetry.<Family>`.

### 2.1 Folder conventions inside shared projects

Projects that several agents contribute to use one folder per area. Each folder is owned as in §2:

```
src/Veyra.Application/
├── Jobs/  Generation/  Catalog/  Export/  Runs/  Validation/  Settings/  Diagnostics/   # AG-12
├── Content/      # AG-09 (IContentService)
├── Workbench/    # AG-16 (IWorkbenchService, query text parser)
├── Learn/        # AG-16 (IChallengeService)
└── Replay/       # AG-17 (IReplayService)

src/Veyra.Gui/
├── App/  Shell/  DesignSystem/  Resources/                    # AG-15
└── Features/
    ├── Home/  Generate/  Runs/  Compare/  Content/  Settings/  # AG-15
    ├── Replay/                                                 # AG-15, AG-17 required reviewer
    ├── Workbench/                                              # AG-16
    └── Learn/                                                  # AG-16

tests/Veyra.Tests/
├── Architecture/  Aot/                                         # AG-01
├── TestInfrastructure/  Realism/  Safety/  Fuzz/               # AG-19 (fuzz targets reviewed by the code owner)
├── Determinism/                                                # AG-02, AG-19 required reviewer
└── <Project>/<Area>/                                           # the owner of the code under test
```

`content/packs/veyra.core/` uses one folder per content kind. Each kind's folder is owned by AG-10
together with the kind owner in [content packs §5](../specifications/content-packs.md#5-content-kinds).

## 3. Ownership map and required reviewers

This table is the source for `.github/CODEOWNERS`, which AG-01 generates in Phase 0 once the
repository is hosted on GitHub. Until then, reviewers are assigned by hand from this table.

| Path or namespace | Owner | Required reviewers |
|---|---|---|
| `Directory.*.props`, `global.json`, `.editorconfig`, `eng/**`, CI workflows | AG-01 | Project owner for policy changes |
| `Directory.Packages.props` | AG-01 | The consuming agent; an ADR for every new package |
| `src/Veyra.Core/Primitives`, `Time`, `Randomness`, `Text`, `Validation` | AG-02 | AG-04 |
| `src/Veyra.Core/World`, `Environment` | AG-03 | AG-04 for entities used by actions |
| `src/Veyra.Core/Simulation`, `Behaviors`, `Observations` | AG-04 | Platform agents for observation payload changes |
| `src/Veyra.Core/Correlation` | AG-04 | Platform agents, AG-19 |
| `src/Veyra.Core/Telemetry` (framework), `Evidence` (framework) | AG-04 | AG-11, AG-18 |
| `src/Veyra.Core/Platforms/Windows`, `Telemetry/Windows`, `Telemetry/Endpoint` | AG-05 | AG-19 for schema changes |
| `src/Veyra.Core/Platforms/Network`, `Linux`, `Web`, `Mail`, and their `Telemetry` folders | AG-06 | AG-19 for schema changes, AG-05 for IIS and Microsoft-hosted mail |
| `src/Veyra.Core/Platforms/Cloud`, `Telemetry/Cloud` | AG-07 | AG-19 for schema changes |
| `src/Veyra.Core/Scenarios` | AG-08 | AG-19 for new activities |
| `src/Veyra.Core/Evidence/*` (concrete stores and renderers) | AG-18 | AG-19 for new artifact kinds |
| `src/Veyra.Core/Definitions` | AG-09 | The kind owner |
| `src/Veyra.Content`, `schemas/` | AG-09 | AG-19 for lint and limits |
| `content/packs/veyra.core/**` | AG-10 | The kind owner. AG-19 for scenarios, activities, and script or document assets |
| `src/Veyra.Exporters` | AG-11 | The source owner for native format details |
| `src/Veyra.Application` (AG-12 folders) | AG-12 | AG-14, AG-15 for facade changes |
| `src/Veyra.Infrastructure` | AG-13 | AG-12 |
| `src/Veyra.Replay` | AG-17 | AG-19 for safety guards |
| `src/Veyra.Cli` | AG-14 | AG-16 for `workbench` and `challenge` commands, AG-17 for `replay` |
| `src/Veyra.Gui` | AG-15 or AG-16 per §2.1 | AG-15 for any design-system change |
| `tests/fixtures/**` | The owner of the tests that use them | AG-19 for reference-derived fixtures |
| `benchmarks/**` | AG-19 (harness), module owners (benchmarks) | none |
| `docs/architecture/*`, `docs/specifications/*` | The owners in each document's header | Consumers named in the document |
| `docs/adr/*` | The proposing agent | Project owner accepts |
| `docs/roadmap/*` | Project owner | AG-01, AG-19 |

## 4. Contracts between agents

### 4.1 Code contracts

Code contracts are public types tracked by PublicApiAnalyzers. The owner may change them only
through §5.

| Contract (examples) | Location | Owner | Main consumers |
|---|---|---|---|
| Identifiers, `SimInstant`, `Diagnostic`, `IEntityId` | `Veyra.Core.Primitives`, `.Validation` | AG-02 | Everyone |
| `DeterministicRandom`, `IDistribution`, `DeterministicMath`, `TimeZoneRules` | `Veyra.Core.Randomness`, `.Time` | AG-02 | AG-03, AG-04, platform agents, AG-08, AG-18 |
| World entities, `WorldChange`, `IWorldGenerator` | `Veyra.Core.World`, `.Environment` | AG-03 | AG-04, platform agents, AG-08, AG-18 |
| `ActionRequest`, `IActionHandler`, `ActionRegistry`, `ActionContext`, `CausalContext`, `CausalLabel` | `Veyra.Core.Simulation` | AG-04 | Platform agents, AG-08 |
| Observation payloads | `Veyra.Core.Observations` | AG-04 | Platform agents, AG-18 |
| `ISensor`, `SensorContext`, `TelemetryRecord`, `SequencedRecord`, `ISourceSchema`, `FieldDefinition` | `Veyra.Core.Telemetry` | AG-04 | Platform agents, AG-11 |
| `IEvidenceStore` | `Veyra.Core.Evidence` | AG-04 | AG-18, platform agents |
| `ISimulationOutput`, `IRecordSink`, `IProvenanceSink`, provenance records | `Veyra.Core.Simulation` | AG-04 | AG-11, AG-12 |
| `ObservableKey`, `IObservableKeyExtractor`, `PivotRule`, `IPrincipalNameFormatter`, `ICorrelationValidator` | `Veyra.Core.Correlation` | AG-04 | Platform agents, AG-12, AG-16, AG-19 |
| Source schemas and record types per family, for example `WindowsEventRecord` | `Veyra.Core.Telemetry.<Family>` | The platform agent | AG-11, AG-16, AG-19 |
| `IScenarioCompiler`, `ScenarioPlan`, `DetectionDefinition`, answer-key types | `Veyra.Core.Scenarios` | AG-08 | AG-12, AG-16 (required reviewer for `DetectionDefinition`) |
| `IContentSource`, `IContentLoader`, content DTOs | `Veyra.Content` | AG-09 | AG-12, compilers of every kind |
| `IExportFormat`, `IExportWriter`, `ICanonicalDatasetWriter`, `ICanonicalDatasetReader`, `IBundleWriter`, `IOutputStore` | `Veyra.Exporters` | AG-11 | AG-12, AG-13 (implements `IOutputStore`), AG-16, AG-17 |
| `IReplayTarget`, `ReplayPacing`, `ReplayRebase` | `Veyra.Replay` | AG-17 | AG-12, AG-14, AG-15 |
| `OperationResult<T>`, `IJobManager`, and the facade services | `Veyra.Application` | AG-12, or AG-09, AG-16, AG-17 for their services | AG-14, AG-15, AG-16 |
| `VeyraServiceCollectionExtensions.AddVeyra` | `Veyra.Infrastructure` | AG-13 | Hosts. Every service owner adds its registrations here, reviewed by AG-13 |

### 4.2 Data contracts

| Contract | Specification | Owner | Versioning |
|---|---|---|---|
| Content API `veyra/v1` (all kinds) | [Content packs](../specifications/content-packs.md), [scenario DSL](../specifications/scenario-dsl.md) | AG-09 (format), kind owners (semantics) | Additive only within v1 ([architecture §9.9](01-architecture-overview.md#99-versioning)) |
| Canonical dataset `vcd/1` | [Export and run layout §3](../specifications/export-and-run-layout.md#3-canonical-dataset-vcd1) | AG-11 | Readers support every earlier version (VCD-6) |
| Run directory, `run.json`, `spec.json` | Export and run layout §2, §7, §8 | AG-12 | Additive within a manifest version |
| Data directory, `catalog.db`, workbench index | Export and run layout §1, §9 | AG-13 | Forward-only migrations ([ADR-0012](../adr/0012-sqlite-persistence.md)) |
| Native export formats | Export and run layout §4, telemetry sources | AG-11 (writers), source owners (schemas) | Follow the real product's format. Changes need verification evidence |
| `veyra.cli/1`, `veyra.progress/1`, exit codes | [CLI §5, §6](05-cli-command-structure.md#5-output) | AG-14 | Additive only within a major version |
| Diagnostic codes | §4.3 | The range owner | Codes are never reused or renumbered |
| Correlation invariants and pivots | [Event correlation §5, §6](../specifications/event-correlation.md#5-invariants) | AG-04 | IDs never reused. Severity changes are contract changes |
| `GeneratorEpoch` | [ADR-0006](../adr/0006-deterministic-generation.md) | AG-02 | Incremented by any change that alters output bytes for identical inputs |

### 4.3 Diagnostic code ranges

Codes inside each range of
[architecture §9.3](01-architecture-overview.md#93-errors-and-diagnostics) are allocated as follows.
An owner allocates codes in its block in order and documents each one before merging.

| Block | Owner | Area |
|---|---|---|
| VY1000–VY1199 | AG-09 | Reading, parsing, schema, references |
| VY1200–VY1299 | AG-08 | Scenario semantics |
| VY1300–VY1319 | AG-03 | Blueprint and misconfiguration semantics |
| VY1320–VY1339 | AG-04 | Behavior profile semantics |
| VY1340–VY1349 / VY1350–VY1359 / VY1360–VY1369 | AG-05 / AG-06 / AG-07 | Platform and sensor profile semantics |
| VY1370–VY1379 | AG-02 | Time zone and calendar semantics |
| VY1380–VY1499 | AG-09 | Catalogs, datasets, manifests, locks, digests, authoring quality (for example VY1420, VY1430) |
| VY1500–VY1599 | AG-19 (rules), AG-09 (engine) | Safety lint |
| VY2000–VY2399, VY2500–VY2999 | AG-03 | World and environment generation (for example VY2101) |
| VY2400–VY2499 | AG-19 | Anti-repetition and realism metrics on generated output (for example VY2400) |
| VY3000–VY3099 | AG-04 | Engine and scheduling |
| VY3100–VY3199 | AG-08 | Scenario execution (for example VY3104) |
| VY3200–VY3299 / VY3300–VY3399 / VY3400–VY3499 | AG-05 / AG-06 / AG-07 | Platform action handlers |
| VY3500–VY3599 | AG-18 | Evidence collection and rendering |
| VY4000–VY4099 | AG-04 | Record validation framework |
| VY4100–VY4399 / VY4400–VY4699 / VY4700–VY4899 | AG-05 / AG-06 / AG-07 | Record validation per source |
| VY5000–VY5999 | AG-04 | Correlation invariants (5000 + the COR number) |
| VY6000–VY6999 | AG-11 | Export |
| VY7000–VY7999 | AG-17 | Replay |
| VY8000–VY8599 | AG-12 | Application, jobs, runs |
| VY8600–VY8799 | AG-16 | Workbench and challenges |
| VY9000–VY9999 | AG-13 | Infrastructure, IO, persistence, environment checks |

Unlisted blocks (VY3600–VY3999, VY4900–VY4999, VY8800–VY8999) are reserved. AG-01 assigns
them on request.

## 5. Contract change process

### 5.1 What needs a contract change

A change needs a contract change proposal (CCP) when it:

- changes a public type in §4.1 (shown by the PublicAPI files);
- changes a data contract in §4.2, including adding a field;
- adds, removes, or changes the meaning of a diagnostic code, invariant, pivot, identifier
  format, or exit code;
- changes behavior that another agent relies on and that a specification documents, such as
  ordering, timing semantics, or which observations an action emits;
- alters output bytes for identical inputs, which also requires a `GeneratorEpoch` increment.

A CCP is **not** needed for:

- internal refactoring with no public API delta;
- bug fixes that restore documented behavior, although they may still need an epoch increment;
- new tests;
- editorial documentation fixes.

### 5.2 Change classes

| Class | Examples | Approval |
|---|---|---|
| **Additive** | New optional member, new diagnostic code, new export format, new optional content field | Contract owner, after consumers acknowledge |
| **Breaking** | Removing or renaming a member, changing semantics, tightening validation | Contract owner, every consuming agent, and the project owner. A stable data contract (§4.2) needs a new major version plus a migration path |
| **Output-changing** | Different records for the same inputs | Contract owner and AG-02 (epoch). AG-19 when realism or validation results change |
| **Safety-relevant** | Lint rules, replay guards, new activities, assets that resemble attacker tooling | AG-19 and the project owner |

An additive change to an `enum` that consumers switch over is breaking unless the contract
requires consumers to handle unknown values.

### 5.3 Steps

1. **Propose.** The proposing agent opens a pull request that changes **only the specification**,
   labeled `contract-change`, with the template in §5.4. A draft implementation may be linked
   but is not merged.
2. **Review.** The contract owner and every consuming agent named in §4 review. Consumers state
   the impact on their area. The review window is 3 working days. Silence is not approval: after
   the window, the contract owner asks the project owner to decide.
3. **Decide.** The specification pull request is merged when the approvals in §5.2 are present.
   Architectural decisions also get an ADR.
4. **Implement.** The provider implements first, with new members in `PublicAPI.Unshipped.txt`.
   Consumers adapt in their own pull requests. A breaking change keeps the old member marked
   `[Obsolete]` with a pointer to the CCP until every consumer has moved, and is removed within
   the same phase.
5. **Close.** When all consumers have moved, the CCP is closed with links to the pull requests,
   and the shipped API files are updated at the next release.

Contracts needed by a phase are **frozen at the start of the phase**. Within a phase, only
additive changes are approved without the project owner, except for urgent fixes.

### 5.4 Proposal template

```markdown
## Contract change proposal: <title>

- Contract: <type, schema, code range, or invariant> (owner: AG-xx)
- Class: Additive | Breaking | Output-changing | Safety-relevant
- Consumers affected: AG-xx (impact), AG-yy (impact)

### Motivation
### Specification change
<link to the specification diff>
### Compatibility and migration
### Determinism
GeneratorEpoch change: yes | no. Golden digests affected: <list>
### Tests
<new or changed tests; which acceptance tests are affected>
### Rollout
<order of pull requests; removal of obsolete members>
```

## 6. Review rules

| # | Rule |
|---|---|
| RV-1 | Every pull request needs approval from the owner of each touched path and from the required reviewers in §3 |
| RV-2 | An agent never approves its own pull request. In single-owner areas, a consuming agent reviews |
| RV-3 | Contract changes follow §5. A pull request that changes a PublicAPI file without a linked CCP is rejected, unless the change only moves entries from Unshipped to Shipped at a release |
| RV-4 | Changes to golden digests need AG-02 approval and an epoch increment (DOD-5) |
| RV-5 | Changes to native-format snapshots need the source owner's approval and a link to verification evidence |
| RV-6 | New activities, scenarios in the phishing, ransomware-like, or web application families, script or document assets, replay targets, and lint changes need AG-19 approval ([synthetic data policy §10](../specifications/synthetic-data-policy.md#10-review-process)) |
| RV-7 | New or upgraded packages need AG-01 approval and an ADR ([dependency evaluation §10](07-dependency-evaluation.md#10-adding-or-upgrading-a-dependency)) |
| RV-8 | Design-system changes (tokens, styles, shared controls) need AG-15 approval, even inside AG-16 features |
| RV-9 | Registries (`ActionRegistry`, sensor and export-format tables, `AddVeyra`) use one entry per line in sorted order, so parallel additions merge cleanly. The registry owner reviews every change |
| RV-10 | Disagreements go to the project owner, who decides and records architectural outcomes as ADRs |

## 7. Working agreements for parallel development

- **Branches:** `<type>/<agent>-<topic>`, for example `feat/ag05-logon-4624`. Work stays on short-lived
  branches merged by pull request. History is never force-pushed.
- **Commits:** Conventional Commits with the project or namespace as scope, for example
  `feat(core-windows): emit 4625 for failed network logons`. Commits are small and each one builds.
- **Order within a phase:** foundations (AG-02), then framework contracts (AG-04, AG-09, AG-11,
  AG-12), then producers (platform agents, AG-03, AG-08, AG-18), then consumers (AG-14, AG-15,
  AG-16, AG-17). Specifications for all of them are agreed before implementation starts.
- **Test doubles:** consumers use fakes of other agents' contracts in `tests/` only. The fakes
  are owned by the consumer and replaced by integration tests when the provider lands.
- **Decisions are written down:** in a specification, an ADR, or a CCP. Agreements made only in
  chat are not binding.
- **Shared fixtures:** golden runs and reference fixtures are changed only by their owner (§3),
  because many agents' tests depend on them.

## 8. Staffing by phase

| Agent | P0 | P1 | P2 | P3 | P4 | P5 |
|---|---|---|---|---|---|---|
| AG-01 Platform & Build | ● | ● | ● | ● | ● | ● |
| AG-02 Foundations | ● | ● | ○ | ○ | ○ | ○ |
| AG-03 World & Environment | | ● | ● | ● | ● | ● |
| AG-04 Simulation Engine | | ● | ● | ● | ● | ○ |
| AG-05 Windows/AD | | ● | ● | ● | ○ | ○ |
| AG-06 Linux & network | | ● | ● | ● | ○ | ○ |
| AG-07 Cloud | | | | | ● | ○ |
| AG-08 Scenarios | | ● | ● | ● | ● | ○ |
| AG-09 Content System | ● | ● | ● | ○ | ○ | ● |
| AG-10 Content Authoring | | ● | ● | ● | ● | ● |
| AG-11 Exporters | | ● | ● | ● | ● | ○ |
| AG-12 Application Services | | ● | ● | ● | ○ | ○ |
| AG-13 Infrastructure | | ● | ● | ○ | ○ | ○ |
| AG-14 CLI | | ● | ● | ● | ○ | ○ |
| AG-15 GUI shell and design system | ○ | | ● | ● | ○ | ● |
| AG-16 Workbench and Learn | | | ● | ● | ○ | ○ |
| AG-17 Replay | | | | ● | ○ | ○ |
| AG-18 Evidence | | | | ● | ● | ○ |
| AG-19 Quality & Realism Lab | ● | ● | ● | ● | ● | ● |

● main work in the phase. ○ maintenance, reviews, or small additions. AG-06 is active in Phase 1
for `dns.zeek`, `firewall.pfsense`, and the shared network model. AG-15 joins the G0.4 GUI spike
in Phase 0.

## 9. Decision rights

| Decision | Decides | Consulted |
|---|---|---|
| Scope, phase exit, release | Project owner | AG-01, AG-19 |
| Architecture (ADRs) | Project owner | Proposing agent, affected agents |
| Contract changes | Contract owner, or the project owner for breaking changes (§5.2) | Consumers |
| Realism acceptance and VR status | AG-19 | Source owner |
| Safety approval | AG-19, with the project owner for exceptions | AG-08, AG-09 |
| Dependencies and build policy | AG-01, with an ADR accepted by the project owner | Consuming agent |
| Visual design | AG-15 | AG-16 |
