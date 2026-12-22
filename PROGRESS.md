# Phase 1 progress (branch `feat/phase-1`, from `feat/phase-0` 21473af)

Read this first when resuming. Requirements: `docs/roadmap/acceptance-criteria.md` §4.2. User guide: `docs/user-guide/phase-1.md`. Realism review package: `docs/review/qa-1/README.md`.

## Status

Every documented Phase 1 capability has an implementation and tests, **except** the items in "Not done" below. **Phase 1 cannot exit** until (a) the expert realism review QA-1 has
happened and its thresholds are met, (b) the throughput deviation of P1-6 is accepted in writing by the owner or fixed, and (c) the open VR items are verified (P1-9) or named sources are
accepted as preview. None of these three can be done by the implementation.

`dotnet build Veyra.slnx -c Release`: 0 warnings, 0 errors. `dotnet test --project tests/Veyra.Tests -c Release`: **421 tests** (417 plus the CLI precedence, markup, exit-code and cancellation tests).
CI run 50907240358 on commit a358d72 (421 tests): all 6 jobs green; the previous run 50905173697 on b9a1fdb (417 tests) was green too (build and test, and Native AOT smoke, on win-x64, linux-x64 and osx-arm64). Pinned golden digests matched in the JIT tests on all three OS and in the AOT binary on all three OS.

## Beginner commands (2026-12-21, owner request)

- Added `quickstart`, `preset` (list, show, save, delete), `study`, `runs path` and `generate --preset`. They are not in `docs/architecture/05-cli-command-structure.md`; the owner asked for them directly. The engine and content are unchanged.
- `generate` now names failed validation checks, and the `--dry-run` estimate was recalibrated (165 records per employee and day, from the seven presets).
- 424 tests pass locally on Windows, and the commands were tried on a win-x64 AOT binary. CI run 50934304551 (commit 023232f): all 6 jobs green.
- Known defects found while testing, not fixed:
  - `stale-mobile-lockouts` with `windows-default` always fails SCH-04 (6 of 6 seeds). The check hardcodes "at least 4 sources" and this combination yields 3, although the scenario lists the posture as supported.
  - `briefing.md` always lists `windows.sysmon` as a source, although `windows-default` does not deploy Sysmon. This affects the `low-visibility` preset.

## What changed in this milestone (content system)

- **18 content kinds** compile from the `veyra.core` pack (`content/packs/veyra.core`, embedded): ContentPack, Dataset, MisconfigurationCatalog, TimeZoneCatalog, HolidayCalendar, Catalog (OS builds with
  temporal validity, and the safety lists), AttackCatalog, ActivityProfile, Grammar, TemplateSet, PlatformProfile, SensorProfile, SensorPosture, BehaviorProfile, EnvironmentBlueprint, Scenario, QuestionSet, AnswerKey.
- **Core holds no data tables**: names, destinations, time zone, holidays, OS builds, platform images and lineage, clock parameters, behaviors, sensor postures, the blueprint's network plan, scenario text, questions
  and answers all come from the pack. Core contains the *mechanics* (activities, handlers, sensors).
- **Scenario DSL compiler** (`ScenarioCompiler`, `ScenarioPlanner`, `ScenarioEvaluator`): bindings (select with attribute tests and fallback, external, device, user list), world modifications, a timeline DAG with
  `after`/`within`/`requires`/`goto`, expectations, detections (aggregate and sequence), question sets, answer keys, noise, parameters, test matrix, and the VY12xx diagnostics. Activities are code in an explicit catalog.
- Postures change what is recorded (`--posture`); expectations are reported *not observable* when the posture cannot see them; required ones refuse the posture (VY3104). Holidays remove workdays.
- **Safety lint VY1501 to VY1517** on every pack file and on every generated record (SAF-04), with allow and deny lists from the built-in pack that a third-party pack cannot override.
- **Correlation invariants** COR-001, 011, 012, 013, 015, 020, 021, 022, 023, 090, 091 on every run. They found two real defects, now fixed: 4672 was written before its 4624, and 4634 before 4647.
- CLI: `content list|show|validate|explain|pack|schema export`, `--posture`, `--param`, `--allow-projected-versions`, settings precedence (option > environment > settings.json > default), `--content` rejected for `generate`.
- Dataset weights are now **uniform (1)**. No frequency evidence is available, so none is invented (see Deviations).

## Acceptance criteria map (`docs/roadmap/acceptance-criteria.md` §4.2)

| Criterion | Evidence | State |
|---|---|---|
| P1-1 module acceptance tests | table "Module acceptance tests" below | Partly: see the table |
| P1-2 specification suites | table "Specification suites" below | Partly: see the table |
| P1-3 golden runs validate with zero errors | `RunPipelineTests`, `CorrelationInvariantTests.Golden_Runs_Satisfy_Every_Implemented_Invariant` (3 scenarios x postures), 27 combinations of scenario, posture and seed run by hand with 0 errors | Verified |
| P1-4 QA-1 expert review | `docs/review/qa-1/` package prepared | **Not done: needs a human expert** |
| P1-5 QA-2 determinism matrix | `eng/determinism/golden-digests.txt` checked by `CrossPlatformDeterminismTests` (JIT) and by `aot-smoke.ps1/.sh` (Native AOT) on win-x64, linux-x64, osx-arm64; CI run 50905173697 | Verified |
| P1-6 QA-3 memory and throughput | measurements below | Memory **verified** (max 486 MB at 1,000 employees x 30 days, limit 1.5 GB). Throughput target **not met on the measuring machine** (below). Needs an owner decision |
| P1-7 QA-7 safety | `SafetyLintTests` (SP-AT-01..05, 16 seeded violations all caught, QA-7 fixture VY1501 and VY1505), SAF-04 on every run | Verified |
| P1-8 QA-8 AOT | CI AOT smoke on three RIDs: zero warnings (warnings as errors), cold start `veyra version`: win 22.1 ms, linux 14.9 ms, osx-arm64 15.0 ms (budget 60 ms) | Verified |
| P1-9 all six sources verified | the six sources are produced, exported and tested; VR items are all Open | **Not done**: sources stay *preview* until the VR items are verified or the owner accepts them |
| P1-10 user guide | `docs/user-guide/phase-1.md` | Done |

### Measurements (QA-3, EX-AT-07, architecture §9.8; `benchmarks/Veyra.Benchmarks`, win-x64, JIT unless stated, run-to-run variation is large on this machine)

| Workload | Records | Time | Records/s | Peak working set | Disk |
|---|---|---|---|---|---|
| 60 employees x 30 days (the Phase 1 maximum), AOT CLI, 3 exports, provenance, validation, lint | 266,833 | 5.6 s | 47,600 | **57 MB** | 213 MB |
| same, harness | 266,708 | 3.8 to 7.3 s | 36,000 to 70,000 | 96 to 98 MB | 212 MB |
| 1,000 employees x 30 days (EX-AT-07), 3 exports, provenance, validation, lint | 3,964,258 | 46.6 to 89.3 s (3 runs) | 44,000 to 85,000 | **383 to 486 MB** | 3.1 GB |
| 1,000 x 30, one export (`evtx-xml`) | 3,964,258 | 68.5 to 73.8 s (2 runs) | 54,000 to 58,000 | 483 to 486 MB | 2.5 GB |
| 1,000 x 30, engine and sensors only (records counted, nothing written) | 3,964,258 | 8.2 to 14.6 s (4 runs) | 271,000 to 485,000 | 102 to 105 MB | none |
| 1,000 x 30, engine + canonical + provenance + one export, written to a null store (no disk) | 3,964,258 | 26.5 s | 149,600 | 302 MB | none |

Reading: peak memory is bounded and far below 1.5 GB at any size measured. The engine is near its 300,000 observations/s target (271,000 to 485,000 items/s). The end-to-end target of 150,000 records/s for
"canonical plus one export" is **met when nothing is written to disk (149,600/s) and not met with real writes (54,000 to 85,000/s)**: on this developer machine file system writes dominate and vary a lot
(Defender, 10,000+ open streams for 1,000 workstations). The target assumes a reference machine with NVMe and 8+ performance cores, which was not available. Per the testing strategy (§7), targets are
tracked, not gates, until the end of Phase 1; P1-6 requires "targets met, or a deviation accepted by the owner in writing". **This needs an owner decision, or a measurement on the reference machine.**

## Module acceptance tests (P1-1)

| ID | Evidence | State |
|---|---|---|
| M01-AT-1 identical output on 3 OS | `CrossPlatformDeterminismTests` + AOT smoke goldens, CI | Done |
| M01-AT-2 RNG and `DeterministicMath` vectors | Phase 0 `DeterministicMathTests`, `RandomStreamTests` | Done (Phase 0) |
| M01-AT-3 time zones vs oracle | Phase 0 `TimeZoneRulesOracleTests` (not re-run against the pack's five zones separately; each zone's POSIX rule is validated at load) | Done (Phase 0) |
| M01-AT-4 scheduler properties | `SchedulerAndSinkBufferTests` | Done |
| M01-AT-5 back-pressure, cancellation <= 1 s | `ScaleTests.Peak_Working_Set_Does_Not_Grow_With_The_Length_Of_The_Run`, `CancellationTests` | Done |
| M01-AT-6 throughput | measurements above | **Deviation, owner decision** |
| M02-AT-1 golden samples per record kind, structural validators | 10 snapshot tests (`ExportFormatTests`), SCH-01..04 | Partly (no per-event-kind golden samples; the snapshots cover one file per format) |
| M02-AT-2 COR invariants on golden runs | `CorrelationInvariantTests` | Partly: 11 of the ~30 Phase 1 invariants (list below) |
| M02-AT-3 scenario test matrix | `ScenarioDslTests.Scenario_Test_Matrix_Passes` (3 scenarios), `veyra scenario test` | Done |
| M02-AT-4 handler effect specs, table-driven | not table-driven; behavior covered by pipeline, invariant and posture tests | **Not done** |
| M02-AT-5 VR items Verified | all Open | **Not done (needs reference evidence)** |
| M03-AT-1 DM invariants, 100 seeds, size bands | `WorldAndPostureTests` (100 seeds x 8, 25, 60 employees: uniqueness, counts, ranges) and the OS-build rule (CP-AT-07) | Partly: only the invariants that exist for this blueprint |
| M03-AT-2 stage independence | the generator is one stage | **Not done** |
| M03-AT-3 AR-1, AR-3, AR-8 | `AntiRepetitionTests` | Done |
| M03-AT-4 blueprint distinguishing features (domain model §7.2) | not checked | **Not done** |
| M03-AT-5 1,000-employee world <= 5 s | `ScaleTests.A_1000_Employee_World_Is_Generated_Quickly_And_Consistently` | Done |
| M06-AT-1 AOT zero warnings | CI AOT publish with warnings as errors on three RIDs | Done |
| M06-AT-2 help snapshots for every command | command tree snapshot only (`CommandTreeSnapshotTests`); no help text snapshots | Partly |
| M06-AT-3 JSON validates against published schemas | `CliProcessTests.Json_Output_Validates_Against_The_Published_Cli_Schema` (16 commands, including failures) | Done |
| M06-AT-4 exit codes | `CliProcessTests.Exit_Codes_Match_The_Specification` (0, 2, 3, 4); 1, 5 and 130 are not tested | Partly |
| M06-AT-5 cold start | CI numbers above | Done |
| M06-AT-6 end to end through the published exe | AOT smoke: version, generate, validate, golden digests; `export` is tested through the JIT build | Partly |
| M11 Phase 1 parts: AT-1 reindex, AT-2 verify, AT-3 regenerate from lock, AT-5 delete | `RunPipelineTests`, `LockReplayTests`, `CliProcessTests` | Done (regenerate is tested through the service, not the `runs regenerate` command) |

## Specification suites (P1-2)

| ID | Evidence | State |
|---|---|---|
| EC-AT-01 golden run passes every Phase 1 invariant | `CorrelationInvariantTests.Golden_Runs_Satisfy_Every_Implemented_Invariant` | Partly (implemented invariants only) |
| EC-AT-02 mutation tests | `CorrelationInvariantTests.One_Corrupted_Record_Is_Reported_As_Exactly_That_Violation` (11 invariants) | Partly |
| EC-AT-03 pivot recall and precision | only PIV-01 (existence of the pivot) | **Not done** |
| EC-AT-04 name representation | not implemented | **Not done** |
| EC-AT-05 identifier allocators | PID multiples of 4 and uniqueness (COR-021), LUID uniqueness (COR-012); no property tests of allocators | Partly |
| EC-AT-06 Community ID vectors | no Phase 1 source emits a Community ID | Not applicable |
| EC-AT-07 cross-run alignment | needs `compare` (Phase 2) | Not done |
| EC-AT-08 learner exports contain no internal ids or labels | `BundleLeakScanTests`, `ScenarioDslTests.Learner_Bundle_Contains_No_Ground_Truth_From_The_Scenario` | Done |
| SD-AT-01..07 | `ScenarioDslTests`, `ContentKindTests.Every_Pack_Document_Round_Trips...` | Done |
| CP-AT-01 | `ContentPackTests.BuiltIn_Pack_*` (digest depends on bytes; LF enforced by `.gitattributes`; CI on three OS) | Done |
| CP-AT-02 | `Folder_And_Archive_Forms_Have_Identical_Digests`, `CliProcessTests.Content_Explain_Pack_And_Schema_Export_Work` | Done |
| CP-AT-03, CP-AT-04 | Phase 0 `ZipContentSource` and YAML tests, fuzz target | Done (Phase 0) |
| CP-AT-05 | fixtures for VY1100-1104, 1201, 1202, 1210, 1211, 1220, 1221, 1230, 1240, 1250, 1260, 1270, 1400, 1405, 1420-1422, 1430, 1501-1517, 2101 | Done for the codes the loader emits; VY1410-1412 (dependencies) are not implemented except VY1412 in `runs regenerate`, untested |
| CP-AT-06 anti-repetition on golden runs | `AntiRepetitionTests`: AR-1, AR-3 (browsing), AR-6, AR-7, AR-8. AR-2, AR-4, AR-5 measure generated documents, email and text families; Phase 1 generates none | Partly, by scope |
| CP-AT-07 temporal validity | `ContentKindTests.Os_Build_Picks_Are_Never_Released_After_The_Install_Date` (200 seeds per catalog), `WorldAndPostureTests.Every_Host_Runs_A_Build_Released_Before_Its_Install_Date` (100 seeds), VY2101 horizon check | Done |
| CP-AT-08 lock replay | `LockReplayTests` (regenerate reproduces the digest; lock holds the pack digest and posture) | Done |
| SP-AT-01..05 | `SafetyLintTests` | Done |
| EX-AT-01 snapshots | `ExportFormatTests.Snapshot_*` (10; line count, SHA-256 and first lines of each file) | Done |
| EX-AT-02 identical values across formats | `ExportFormatTests` (Windows sampled, Zeek and firewall in full), `CanonicalExportTests` (byte-identical export from canonical) | Done |
| EX-AT-03 identical digests on 3 OS | CI | Done |
| EX-AT-04 learner bundle leak scan | `BundleLeakScanTests` | Done |
| EX-AT-05 reindex | `RunPipelineTests.Catalog_Reindex_Restores_Runs` | Done |
| EX-AT-06 well-formedness | `ExportFormatTests` (XML, Zeek TSV and JSON, syslog, CSV via Sep, canonical rules) | Done |
| EX-AT-07 streaming at 1,000 employees x 30 days | measurement above (harness) and `ScaleTests` as the pull-request proxy | Done (full workload by measurement, not in CI) |
| CLI-AT-1 command tree | `CommandTreeSnapshotTests` | Done |
| CLI-AT-2 `--output json` only on stdout | `CliProcessTests` | Done |
| CLI-AT-3 `--no-input` never blocks | `CliProcessTests` | Done |
| CLI-AT-4 markup renders literally | `CliProcessTests.Markup_Characters_In_Content_Derived_Strings_Render_Literally` | Done |
| CLI-AT-5 precedence | `CliProcessTests.Options_Environment_Settings_And_Defaults_Have_The_Documented_Precedence` (`output`, `progress`; other settings do not influence defaults) | Done for the two keys |

**Implemented invariants:** COR-001 provenance chain; COR-011 SID form; COR-012 logon ids unique, referenced sessions exist, logoff last; COR-013 logon GUIDs by package; COR-015 failure branches and lockout counts;
COR-020..023 process parents, ids, exits and lineage (from Sysmon); COR-090 expectation and answer references; COR-091 malicious records trace to a malicious step.
**Not implemented:** COR-002 timestamp re-derivation, 003 (only SCH-01), 004, 010, 014 (no split tokens in the model), 016, 024, 025, 030 RDP sequence, 040-044 flows and firewall rule evaluation, 050-052 DNS resolution
rules, 070 account-management changes, 092 (covered by the bundle scan, not by the validator).

## Not done (needs a decision or a person)

1. **QA-1 expert realism review.** Package ready (`docs/review/qa-1`). Not reviewed. Two defects were found while building the package and are listed there as self-assessed weaknesses: thin DC Security
   background activity, a sparse System log, and Zeek DNS with only `A`/`AAAA` `NOERROR`.
2. **P1-6 throughput** deviation (above): owner acceptance in writing, or a run on the reference machine.
3. **VR items** (all Open) and per-source *verified* labels (P1-9).
4. Spec tests listed as "Not done" or "Partly" above (EC-AT-03/04, M02-AT-4, M03-AT-2/4, the missing invariants, help snapshots).
5. **Licenses**: decided by the owner on 2026-12-21. MIT for the code and the built-in content (`LICENSE`). MITRE ATT&CK technique names stay under MITRE's terms.

## Deviations from the documents (decisions for review)

1. **Content packs.** One pack, the built-in `veyra.core`. Not implemented: user packs under `<data dir>/content`, `--content` for runs (rejected with VY2020), dependencies and overrides (VY1410, VY1411), `content install`
   and `content remove`, catalog types other than OS builds (software, browsers, user agents, internet destinations), partials in templates, `weightBy` in selectors, `{ when: ... }` time expressions, `AQ-1` authoring checks
   (no artifact families yet), and projected catalog entries (`--allow-projected-versions` lets the run proceed, labels `projectedCatalogs`, and hosts keep the newest curated build; no entries are synthesized).
2. **Datasets.** 100 given names, 100 surnames, 40 browse destinations, 20 organization prefixes, uniform weights and `license: MIT`. The earlier rank-based weights were removed because they implied a frequency
   distribution that no evidence supports. Real frequency data (for example the public US Census surname and SSA given-name tables, which the specification names as the intended kind of source) must be downloaded and curated
   with a redistributable license; that download needs explicit permission and was not done.
3. `runs regenerate` re-simulates from `spec.json`; `export` reads the canonical dataset (`CanonicalReader`).
4. `csv-flat` is one CSV per sink; CSV output passes through a stream that drops CR (Sep writes the platform newline). EVTX XML escapes CR as `&#13;`.
5. The JSON envelope for `veyra.cli/1` is written with `Utf8JsonWriter`; progress is plain lines on stderr, no live rendering.
6. `provenance/` holds `records.jsonl` only; no `world/` snapshot, no workbench index, no evidence.
7. Windows model simplifications: no split-token 4624 pairs; the phone authenticates NTLM straight to the DC; Sysmon events 1, 5, 22 only; DC network logons and System-log background events are not modeled.
8. CLI scope as in the user guide. Out-of-scope commands (replay, compare, workbench, challenge) are not registered. `--log-level` and `-v` are accepted and ignored. Exit codes 1, 5 and 130 are not covered by tests.
9. Snapshot tests store line count, SHA-256 and the first lines of each file; a generator change needs `eng/scripts/regenerate-goldens.sh`. `GeneratorEpoch` stays 1: nothing has shipped, but the golden digests changed several
   times in this phase (every change is in git history).
10. **Defaults changed by the content system:** `--days` defaults to 7 (the spray needs about 6 days to complete), and a window ending more than 90 days after 2026-06-30 needs `--allow-projected-versions`.

## Layout added in Phase 1

- `content/packs/veyra.core`: manifest, datasets, catalogs (time zones, holidays, OS builds, ATT&CK, misconfigurations, safety lists), platform, sensors, behaviors, blueprint, activities, templates and three scenarios.
- `Veyra.Content`: `ContentLoader`, kind compilers (`KindCompilers`, `RuntimeKindCompilers`, `ScenarioCompiler`, `DatasetCompiler`), `ContentNode` (YAML and JSON tree), `Safety/` (lint, lists, explanations), `Schema/` (kind schemas), `Catalog/`.
- `Veyra.Core`: `Definitions/` (compiled kinds), `Scenarios/` (planner, activities, evaluator, test matrix, reports), `Text/` (Mustache, grammars, name patterns), plus the engine, world, platforms, sensors and behaviors.
- `Veyra.Application.Runs`: `RunService`, `RunDocuments` (templates), `ScenarioTester`, `ValidationCollector`, `CorrelationInvariants`, `ArtifactSafetyScanner`, `BuiltInContent`.
- `benchmarks/Veyra.Benchmarks`: `scale` (workloads and modes) and `review-package`.
- `eng/determinism/golden-digests.txt`, `eng/scripts/regenerate-goldens.sh`, `eng/scripts/aot-smoke.*`.

## Notes for whoever continues

- Public API: after adding public types run the build and append the RS0016 symbols to `PublicAPI.Unshipped.txt` (sorted with `LC_ALL=C`); remove stale RS0017 lines.
- Style: IDE0008/IDE0007 disagree by context (`var` when the type is evident from the right side); private static fields need a `_` prefix.
- In Windows PowerShell the AOT link step needs `vswhere.exe` on PATH (`C:\Program Files (x86)\Microsoft Visual Studio\Installer`).
- MSBuild treats `x.en-US.tsv` as a satellite-culture resource; the pack is embedded with `WithCulture="false"`.
- A Perl `s|...|...|` with `\|\|` in the pattern treats `\|` as alternation; use `index`/`substr` for edits containing `||`.
- Next steps, in order: owner decisions above; real name and destination frequency data with a license; DC and System-log background activity (the QA-1 package lists it); the missing invariants (COR-030, 040-044, 050-052);
  user packs with dependency resolution; then Phase 2.
