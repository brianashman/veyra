# Implementation Acceptance Criteria

| | |
|---|---|
| Status | Proposed |
| Deliverable | 16. Implementation acceptance criteria |
| Owners | Project owner (phase and release sign-off), AG-19 (realism and safety), AG-01 (build, AOT, dependencies), module owners (their acceptance tests) |
| Related | [Roadmap](roadmap.md), [testing and validation](../architecture/09-testing-and-validation.md), [module specifications](../specifications/module-specifications.md) |

---

## 1. How to use this document

Acceptance happens at five levels. Every criterion is binary and checkable, and its evidence is
recorded in the pull request or release record.

| Level | Applies to | Section |
|---|---|---|
| Definition of done | Every change | §2 |
| Feature definitions of done | Sources, scenarios, blueprints, formats, datasets, commands, screens | §3 |
| Module acceptance tests | M01–M11 and the specification test suites | [Module specifications](../specifications/module-specifications.md) and each specification |
| Phase exit criteria | Each roadmap phase | §4 |
| Release checklist | Every release | §7 |

The realism review rubric (§5) and the non-functional measures (§6) are used by several levels.

## 2. Definition of done for every change

| # | Criterion |
|---|---|
| DOD-1 | CI is green: build with zero warnings (warnings as errors) on Windows and Linux, and every required test category passes |
| DOD-2 | New behavior has tests at the right level ([testing §2](../architecture/09-testing-and-validation.md#2-test-portfolio)). Bug fixes include a regression test |
| DOD-3 | Architecture tests pass. No project reference, package, or namespace dependency outside the documented rules |
| DOD-4 | Public API changes appear in `PublicAPI.Unshipped.txt`. Cross-agent contract changes went through the [contract change process](../architecture/10-agent-ownership.md#5-contract-change-process) |
| DOD-5 | Golden digests are unchanged, or `GeneratorEpoch` is incremented with the reason in the commit message |
| DOD-6 | The safety lint passes. Nothing generated is executed or opened. All data stays synthetic |
| DOD-7 | Affected specifications are updated in the same pull request. An ADR exists where [ADR-0001](../adr/0001-record-architecture-decisions.md) requires one |
| DOD-8 | Every new format or behavior fact is backed by evidence (E1–E5) or tracked as a VR item |
| DOD-9 | No new package without an ADR and an entry in the [dependency evaluation](../architecture/07-dependency-evaluation.md) |
| DOD-10 | Conventional Commit messages, in small, reviewable commits |
| DOD-11 | GUI changes: automation names, keyboard operation, theme and contrast tests pass |

## 3. Feature definitions of done

### 3.1 Telemetry source

1. Source schema per event kind and version, with field definitions and rendering rules.
2. Sensor profile with audit policy or configuration, posture options, timing, and volume targets.
3. Structural validator (VY4xxx) and internal-consistency rules.
4. Golden samples for every event kind and version, tied to evidence.
5. Correlation keys, name representation rules, and pivots, with invariants in the catalog.
6. At least one native export format and the `csv-flat` and canonical representations.
7. VR items for every fact not verified at E1 or E2. The source is labeled **verified** only when
   no VR item affecting emitted fields is `Open`. Otherwise it ships as **preview**.
8. An expert review within the rubric thresholds (§5).

### 3.2 Scenario

1. All required parts:
   - narrative, difficulty, and preconditions;
   - world modifications and a timeline;
   - ATT&CK mappings against the pinned release;
   - expected telemetry, detection opportunities, and hints;
   - a separate answer key and a question set.
2. Its family has a benign twin in the same release.
3. `veyra scenario test` passes for the declared parameter matrix, with at least two seeds and two
   sensor postures. Expectations a posture cannot record are reported as "not observable".
4. Learner outputs contain no answers, labels, or provenance (COR-092, EX-AT-04).
5. The safety lint passes. AG-19 has reviewed it where the policy requires review (new
   activities, script assets, phishing and ransomware families).
6. Difficulty has been calibrated by at least one trial investigation, recorded in the pull request.

### 3.3 Environment blueprint

1. Every distinguishing feature and typical misconfiguration in the
   [blueprint table](../architecture/03-domain-model.md) is present and verifiable in the
   generated world.
2. Validation passes at minimum, default, and maximum sizes, with anti-repetition metrics within
   thresholds.
3. Supported time zones and locales are covered by the catalog's temporal validity.
4. At least one scenario family runs on it.

### 3.4 Export format

1. A specification section with layout, encoding, line endings, and rotation naming.
2. Golden samples. Values identical to the canonical dataset (EX-AT-02).
3. Deterministic output (EX-AT-03).
4. Native formats pass E5 parser conformance before being labeled verified.

### 3.5 Dataset

DS-1 to DS-7 are satisfied. Provenance and license were reviewed by AG-19. Anti-repetition
contributions are measured.

### 3.6 CLI command and GUI screen

- **CLI command:** help text, a `veyra.cli/1` JSON output type, rich and plain renderers,
  documented exit codes, and tests (CLI-AT-1 to CLI-AT-5).
- **GUI screen:** loading, empty, error, and populated states. Accessibility requirements
  ([GUI §9](../architecture/06-gui-information-architecture.md#9-accessibility)). Light, dark,
  and high-contrast themes. An automation-tree snapshot. All strings in resources.

## 4. Phase exit criteria

### 4.1 Phase 0: Foundations and verification gates

| # | Criterion |
|---|---|
| P0-1 | Gates G0.1 to G0.5 pass, with evidence records for G0.3 on every release runtime identifier |
| P0-2 | The restored transitive closure and its licenses match the [dependency evaluation §6](../architecture/07-dependency-evaluation.md#6-license-closure), or the evaluation is updated and approved |
| P0-3 | The solution skeleton builds on Windows, Linux, and macOS. Pull-request and nightly pipelines run with the telemetry opt-out. Architecture tests pass |
| P0-4 | `DeterministicRandom` golden vectors and `DeterministicMath` tests produce identical bits on all three operating systems, and accuracy is within 2 ulp |
| P0-5 | The `TimeZoneRules` oracle test passes for every zone in the Phase 1 catalog |
| P0-6 | The YAML front end passes all profile-violation and limit tests, and its fuzz target runs |
| P0-7 | Owner decisions are recorded: OD-DEP-1 to OD-DEP-3, ADR-0022 §4.3, the code and content license, and AOT-OI-6 |
| P0-8 | ADR-0001 to ADR-0024 are Accepted, or amended and Accepted |

### 4.2 Phase 1: Minimal realistic product

| # | Criterion |
|---|---|
| P1-1 | Module acceptance tests pass: M01-AT-1 to 6, M02-AT-1 to 5, M03-AT-1 to 5, M06-AT-1 to 6, and the Phase 1 parts of M11 |
| P1-2 | Specification suites pass: EC-AT-01 to 08, SD-AT-01 to 07, CP-AT-01 to 08, SP-AT-01 to 05, EX-AT-01 to 07 (Phase 1 formats), CLI-AT-1 to 5 |
| P1-3 | The golden runs (small business, 7 days, RDP spray; the same with the benign twin; the benign false-positive scenario) validate with zero errors |
| P1-4 | **QA-1**: expert review of every Phase 1 source within the rubric thresholds (§5), plus a walk of every scenario pivot |
| P1-5 | **QA-2**: the determinism matrix (three operating systems × JIT and AOT) produces identical digests |
| P1-6 | **QA-3**: a 30-day run of the small business at maximum size stays within 1.5 GB peak working set, and the throughput targets are met, or a deviation is accepted by the owner in writing |
| P1-7 | **QA-7**: seeded safety violations are all caught. Output scans of golden runs are clean |
| P1-8 | **QA-8**: the AOT publish has zero warnings on the release runtime identifiers, and the CLI cold start is within 60 ms |
| P1-9 | All six Phase 1 sources are labeled verified, unless the owner explicitly accepts a named source as preview |
| P1-10 | A user guide covers the learner and instructor workflows, from installation to answer checking |

### 4.3 Phase 2: GUI, workbench, learning, Linux and network

| # | Criterion |
|---|---|
| P2-1 | M07-AT-1 to 5, M08-AT-1 to 5, M09-AT-1 to 4, M11-AT-1 to 5, GUI-AT-1 to 5 pass |
| P2-2 | **QA-4**: progress visible within 250 ms, cancellation within 1 s, no UI-thread block over 50 ms |
| P2-3 | Accessibility: automated checks pass. Manual passes with Narrator, NVDA, and VoiceOver are recorded. The Linux AT-SPI result is documented |
| P2-4 | M08-AT-4: first page within 300 ms on a 10-million-record index |
| P2-5 | Every new source meets §3.1 (verified or owner-accepted preview). Every new family meets §3.2. `hybrid-ad-enterprise` meets §3.3 |
| P2-6 | QA-1 expert review of the new sources is within thresholds |

### 4.4 Phase 3: Evidence, email, replay, and impact scenarios

| # | Criterion |
|---|---|
| P3-1 | M04-AT-1 to 5 and M10-AT-1 to 5 pass. Evidence invariants report zero errors on golden runs |
| P3-2 | Replay safety: public targets refused without the flag, TLS validation on by default, the rate ceiling enforced, and no writes to real event logs |
| P3-3 | Binary `evtx` passes E5 conformance before release |
| P3-4 | AG-19 safety reviews of the ransomware-like, phishing, and web-application families are recorded |
| P3-5 | New sources, families, and blueprints meet §3.1 to §3.3 |

### 4.5 Phase 4: Cloud and SaaS

| # | Criterion |
|---|---|
| P4-1 | Cloud sources meet §3.1, including cloud correlation invariants and pivots |
| P4-2 | Cloud identifiers (account, tenant, and organization IDs) follow the synthetic data policy, and output scans are clean |
| P4-3 | New families and blueprints meet §3.2 and §3.3 |

### 4.6 Phase 5: Breadth, hardening, and 1.0

| # | Criterion |
|---|---|
| P5-1 | `managed-service-provider` meets §3.3 |
| P5-2 | Performance targets hold at the largest default blueprint sizes |
| P5-3 | A security review of the tool itself is complete and its findings are resolved (content parsing, archives, templates, queries, replay) |
| P5-4 | Fuzz targets have run without findings for the agreed period |
| P5-5 | The authoring guide and a sample third-party pack are published in the repository |
| P5-6 | The stable contracts (`veyra/v1`, `vcd/1`, `veyra.cli/1`, public APIs) are frozen for 1.0 |

## 5. Realism review rubric (QA-1)

**Sampling.** For each source: 200 records stratified by event kind and time of day, drawn from
the golden run and from one run with a different seed. The reviewer also walks every scenario
pivot from the first observable artifact to the last.

**Reviewer.** An experienced analyst who did not implement the source.

**Severity.**

| Severity | Definition | Examples |
|---|---|---|
| Critical | The record could not exist in the real source, or a policy is violated | A field that does not exist in that event version; an impossible value format; an effect before its cause; a broken cross-source join; a non-reserved public address |
| Major | Possible but implausible in a way an experienced analyst would notice | Uniform timing; round-number sizes; business-hours violations without a reason; unusual process lineage for the role; implausible volume ratios |
| Minor | Cosmetic or rare-but-possible | An unusual but legitimate file name; a slightly atypical user-agent version for the period |

**Thresholds per source sample:** 0 Critical, at most 2 Major (each with an issue and a fix
planned before the next phase exits), and at most 10 Minor.

**Realism tells checklist** (each reviewed explicitly):

- repeated values and visible patterns;
- perfect clocks and identical timing;
- missing background activity;
- identical behavior across users;
- names that look generated;
- impossible host or role combinations;
- unrealistic paths and versions;
- noise that is random instead of caused.

## 6. Non-functional acceptance

| ID | Measure | First enforced |
|---|---|---|
| QA-1 | Rubric thresholds (§5) | Phase 1 |
| QA-2 | Identical canonical digests across Windows x64, Linux x64, macOS arm64, JIT and AOT | Phase 1 |
| QA-3 | Peak working set ≤ 1.5 GB for any run length; throughput targets in [architecture §9.8](../architecture/01-architecture-overview.md#98-performance-and-memory-targets) | Phase 1 |
| QA-4 | Progress ≤ 250 ms, cancellation ≤ 1 s, UI thread never blocked > 50 ms | Phase 2 |
| QA-5 | A new blueprint or scenario needs no code change, and `veyra content validate` gives located diagnostics | Phase 1 (scenarios), Phase 2 (blueprints) |
| QA-6 | An Exporters-internal change touches no other project; public API files show any contract delta | Phase 0 (architecture tests) |
| QA-7 | Seeded safety violations are caught with VY15xx diagnostics | Phase 1 |
| QA-8 | Native AOT publish with zero warnings for the release runtime identifiers | Phase 0 (spike), Phase 1 (product) |

## 7. Release checklist

| # | Item |
|---|---|
| R-1 | Exit criteria of the phase are met and signed off |
| R-2 | CI is green on the release commit, including the nightly matrix |
| R-3 | NuGet audit is clean. `THIRD-PARTY-NOTICES.txt` was generated from the restored closure and reviewed (including the ANGLE attribution and font licenses) |
| R-4 | No VR item affecting a "verified" source is `Open` |
| R-5 | The E5 conformance checklist and manual accessibility passes are recorded |
| R-6 | Bundles contain `SYNTHETIC-DATA-NOTICE.txt`. Learner bundles pass the scanner |
| R-7 | Release notes state the application version, `GeneratorEpoch`, and the `veyra/v1`, `vcd/1`, and `veyra.cli/1` contract versions |
| R-8 | **Nothing is published** (no tag push, package, or release) without the owner's explicit approval |

## 8. Sign-off

| Decision | Who |
|---|---|
| Phase exit, release, scope changes | Project owner |
| Realism (QA-1), safety reviews, VR register | AG-19 |
| Build, AOT, dependency closure, CI | AG-01 |
| Module acceptance tests | The module's owning agent |
