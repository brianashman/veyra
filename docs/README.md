# Veyra Documentation

| | |
|---|---|
| Status | **Proposed.** Awaiting owner approval before implementation starts |
| Date | 2026-12-21 |
| Normative language | **MUST**, **MUST NOT**, **SHOULD**, **MAY** as in RFC 2119 |

If a specification and the architecture overview disagree, the specification wins. Fix the
overview in the same change. A conflict with an accepted ADR goes to the project owner, and the
document that loses is corrected.

## Reading order

| Audience | Read |
|---|---|
| Everyone | [Architecture overview](architecture/01-architecture-overview.md), [roadmap](roadmap/roadmap.md) |
| Core and platform implementers | [Solution dependencies](architecture/02-solution-dependencies.md), [domain model](architecture/03-domain-model.md), [simulation engine](architecture/04-simulation-engine.md), [event correlation](specifications/event-correlation.md), [telemetry sources](specifications/telemetry-sources.md) |
| Scenario and content authors | [Scenario DSL](specifications/scenario-dsl.md), [content packs](specifications/content-packs.md), [synthetic data policy](specifications/synthetic-data-policy.md) |
| Application, CLI, and GUI implementers | [Module specifications](specifications/module-specifications.md), [CLI command structure](architecture/05-cli-command-structure.md), [GUI information architecture](architecture/06-gui-information-architecture.md), [export and run layout](specifications/export-and-run-layout.md) |
| Build and quality | [Dependency evaluation](architecture/07-dependency-evaluation.md), [Native AOT report](architecture/08-native-aot-compatibility.md), [testing and validation](architecture/09-testing-and-validation.md), [acceptance criteria](roadmap/acceptance-criteria.md) |
| Every agent | [Agent ownership](architecture/10-agent-ownership.md), [ADR index](adr/README.md) |

## Deliverables

| # | Deliverable | Document |
|---|---|---|
| 1 | Architecture | [architecture/01-architecture-overview.md](architecture/01-architecture-overview.md) |
| 2 | Solution dependency diagram | [architecture/02-solution-dependencies.md](architecture/02-solution-dependencies.md) |
| 3 | Domain model | [architecture/03-domain-model.md](architecture/03-domain-model.md) |
| 4 | Simulation engine | [architecture/04-simulation-engine.md](architecture/04-simulation-engine.md) |
| 5 | Event correlation | [specifications/event-correlation.md](specifications/event-correlation.md) |
| 6 | Scenario DSL | [specifications/scenario-dsl.md](specifications/scenario-dsl.md) |
| 7 | Content packs | [specifications/content-packs.md](specifications/content-packs.md) |
| 8 | CLI command structure | [architecture/05-cli-command-structure.md](architecture/05-cli-command-structure.md) |
| 9 | GUI information architecture | [architecture/06-gui-information-architecture.md](architecture/06-gui-information-architecture.md) |
| 10 | NuGet dependency evaluation | [architecture/07-dependency-evaluation.md](architecture/07-dependency-evaluation.md) |
| 11 | Native AOT compatibility report | [architecture/08-native-aot-compatibility.md](architecture/08-native-aot-compatibility.md) |
| 12 | Architecture decision records | [adr/README.md](adr/README.md) |
| 13 | Testing and validation strategy | [architecture/09-testing-and-validation.md](architecture/09-testing-and-validation.md) |
| 14 | Phased roadmap | [roadmap/roadmap.md](roadmap/roadmap.md) |
| 15 | Agent ownership boundaries | [architecture/10-agent-ownership.md](architecture/10-agent-ownership.md) |
| 16 | Implementation acceptance criteria | [roadmap/acceptance-criteria.md](roadmap/acceptance-criteria.md) |

Supporting specifications:

- [telemetry sources](specifications/telemetry-sources.md): source schemas, format verification,
  and the realism verification register;
- [synthetic data policy](specifications/synthetic-data-policy.md);
- [export and run layout](specifications/export-and-run-layout.md);
- [module specifications](specifications/module-specifications.md): responsibilities, contracts,
  dependencies, inputs and outputs, acceptance tests, and ownership for modules M01 to M11.

## Identifier prefixes

Rules, requirements, and tests have stable IDs. An ID is never reused.

| Prefix | Meaning | Defined in |
|---|---|---|
| `QA-` | Quality attribute scenarios | [Architecture §2.2](architecture/01-architecture-overview.md#22-quality-attribute-scenarios) |
| `M01`–`M11` | Feature modules | [Module specifications](specifications/module-specifications.md) |
| `DM-INV-` | Domain invariants | [Domain model §6](architecture/03-domain-model.md#6-domain-invariants) |
| `D-` | Determinism rules | [Simulation engine §10](architecture/04-simulation-engine.md#10-determinism-contract) |
| `ID-` | Identifier stability rules | [Event correlation §3.3](specifications/event-correlation.md#33-stability-rules) |
| `COR-` | Correlation invariants (diagnostic VY5000 + number) | [Event correlation §5](specifications/event-correlation.md#5-invariants) |
| `WSEC-`, `SYS-`, … | Per-source consistency rules | [Telemetry sources](specifications/telemetry-sources.md) |
| `E1`–`E5` | Format verification evidence levels | [Telemetry sources §2.4](specifications/telemetry-sources.md#24-verification-methodology) |
| `VR-` | Realism verification register items | [Telemetry sources §10](specifications/telemetry-sources.md#10-realism-verification-register) |
| `P1`–`P6`, `NC-`, `CS-` | Safety principles, no-capability rules, credential rules | [Synthetic data policy](specifications/synthetic-data-policy.md) |
| `DS-`, `CT-`, `AR-`, `AQ-` | Dataset, catalog, anti-repetition, and authoring rules | [Content packs](specifications/content-packs.md) |
| `VCD-` | Canonical dataset rules | [Export and run layout §3](specifications/export-and-run-layout.md#3-canonical-dataset-vcd1) |
| `VY` + 4 digits | Diagnostic codes | [Architecture §9.3](architecture/01-architecture-overview.md#93-errors-and-diagnostics), blocks in [agent ownership §4.3](architecture/10-agent-ownership.md#43-diagnostic-code-ranges) |
| `C1`–`C7`, `G0.`, `OD-DEP-`, `TEL-` | Dependency criteria, Phase 0 gates, owner decisions, telemetry policy | [Dependency evaluation](architecture/07-dependency-evaluation.md) |
| `A-`, `AOT-OI-` | Native AOT coding rules and open items | [Native AOT report](architecture/08-native-aot-compatibility.md) |
| `AG-` | Implementation agents | [Agent ownership §2](architecture/10-agent-ownership.md#2-agent-roster) |
| `RV-`, CCP | Review rules, contract change proposals | [Agent ownership §5, §6](architecture/10-agent-ownership.md#5-contract-change-process) |
| `DOD-`, `P0-`…`P5-`, `R-` | Definition of done, phase exit criteria, release checklist | [Acceptance criteria](roadmap/acceptance-criteria.md) |
| `<area>-AT-` | Acceptance tests (`EC`, `SD`, `CP`, `SP`, `EX`, `CLI`, `GUI`, `M01`…) | The specification of each area |

## Folders

| Folder | Contents |
|---|---|
| [`architecture/`](architecture/) | System architecture, structure, engine, hosts, dependencies, AOT, testing, ownership |
| [`specifications/`](specifications/) | Normative formats and contracts |
| [`adr/`](adr/README.md) | Architecture decision records |
| [`roadmap/`](roadmap/) | Phases and acceptance criteria |
