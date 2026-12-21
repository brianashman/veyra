# Phase 1 progress (branch `feat/phase-1`, from `feat/phase-0` 21473af)

Read this first when resuming. Requirements: `docs/roadmap/acceptance-criteria.md` §4.2. User guide: `docs/user-guide/phase-1.md`.

## Status: all documented Phase 1 requirements have an implementation and tests, except the items under "Not verified" and "Deviations"

One command generates a fictional small business, one of three scenarios, six sources, the canonical `vcd/1` dataset, seven
export formats in three profiles, learner/instructor bundles, six validation reports, and a SQLite catalog entry:
`veyra generate -s rdp-password-spray --bundle learner --bundle instructor`. World data, scenario descriptions, questions and the
misconfiguration catalog come from the built-in `veyra.core` content pack (`content/packs/veyra.core`, embedded in `Veyra.Content`).

## Acceptance criteria map (`docs/roadmap/acceptance-criteria.md` §4.2)

| Criterion | Evidence | State |
|---|---|---|
| P1-1/P1-2 module and spec acceptance tests | 239 tests: scheduler/sink buffer, run generator, pipeline, canonical reader, content pack (CP-AT-01/02/04/05/08 subset), export formats (EX-AT-01/02/04/06), CLI (CLI-AT-1, CLI-AT-2 stdout-JSON, CLI-AT-3 `--no-input`), architecture tests | Partly: see "Not verified" for the spec tests not written |
| P1-3 three golden runs validate with zero errors | `RunPipelineTests` (3 scenarios x validation, verify, bundles) and `ExportFormatTests` golden run | Verified (JIT, all OS in CI) |
| QA-2/P1-5 determinism across 3 OS and JIT/AOT | `eng/determinism/golden-digests.txt` is checked by `CrossPlatformDeterminismTests` (JIT) and by `aot-smoke.ps1/.sh` (Native AOT) on win-x64, linux-x64, osx-arm64; snapshot hashes of every export format are also compared on all three OS | Verified in CI (see CI evidence) |
| QA-3/P1-6 peak memory <= 1.5 GB for the 30-day maximum run | 30 days, 60 employees, AOT binary: 233k records, 4.6 s, peak working set about 62 MB (measured locally before the pack change; not repeated in CI) | Verified locally, win-x64 only |
| QA-7/P1-7 safety scans | `SafetyScanTests` (banned APIs and real tool names in product code), `BundleLeakScanTests` (EX-AT-04), `safety` validation report on every run, content pack placeholder lint (AR-8) | Verified |
| QA-8/P1-8 zero-warning AOT publish and <= 60 ms cold start | `aot-smoke` on all three RIDs: zero IL warnings, `version` cold start median 9.7 to 21.6 ms | Verified (CI numbers below) |
| QA-1/P1-4 expert realism review | none | **Not done: needs a human expert** |
| P1-9 all six sources | all six produced, exported and snapshot-tested | Verified |
| P1-10 user guide | `docs/user-guide/phase-1.md` | Done |

## Test inventory by specification test ID

| Spec ID | Test | Notes |
|---|---|---|
| EX-AT-01 | `ExportFormatTests.Snapshot_*` (10 snapshots: evtx-xml Security/Sysmon/TerminalServices UserData/System, winlog-jsonl, csv-flat, zeek-tsv, zeek-json, syslog pfSense, canonical vcd) | Snapshot = line count, SHA-256 of the whole file, first lines. Baselines are `*.verified.txt` next to the test |
| EX-AT-02 | `Windows_Values_Are_Identical_Across_Canonical_Xml_Jsonl_And_Csv`, `Zeek_Values_...`, `Firewall_Values_...`, `CanonicalExportTests` (byte-identical export from canonical) | Windows: sampled every Nth record per sink; Zeek and firewall: every record |
| EX-AT-03 | `CrossPlatformDeterminismTests` + `aot-smoke` golden digests + snapshot hashes | Matrix run by CI |
| EX-AT-04 | `BundleLeakScanTests`, scan on every `bundle` and in `RunPipelineTests` | |
| EX-AT-05 | `RunPipelineTests.Catalog_Reindex_Restores_Runs` | |
| EX-AT-06 | `EvtxXml_Files_Are_WellFormed...`, `ZeekTsv_Header_And_Field_Counts_Match`, `ZeekJson_Lines...`, `Syslog_Lines_Follow_Rfc3164...`, `CsvFlat_Files_RoundTrip_Through_Sep...`, `Canonical_Files_Follow_VCD_Rules...` | |
| EX-AT-07 | manual measurement only (see QA-3), not a test; target size 1,000 employees is out of Phase 1 scope (limit 60) | |
| CP-AT-01 | `BuiltIn_Pack_Validates_With_Zero_Diagnostics_And_Compiles`, `BuiltIn_Pack_Digest_Is_Stable_And_Matches_The_Source_Folder` | Digest depends only on bytes; LF enforced by `.gitattributes` |
| CP-AT-02 | `Folder_And_Archive_Forms_Have_Identical_Digests` | |
| CP-AT-03, CP-AT-04 | Phase 0 `ZipContentSource` and YAML parser tests | |
| CP-AT-05 | `Invalid_Packs_Are_Rejected_With_The_Expected_Code_And_File` (15 fixtures for the Phase 1 loader codes VY1100-1102, 1400, 1405, 1420-1422, 1430, 1023, 1004) | Codes of later scenario/blueprint stages do not exist yet |
| CP-AT-08 | `Content_Lock_Records_The_Pack_Digest`; `runs regenerate` refuses on a lock mismatch (VY1412) | Lock replay of a different pack version cannot be tested: there is one pack version |
| CLI-AT-1 | `CommandTreeSnapshotTests` (full tree with options, aliases, defaults) | Commands out of Phase 1 scope are absent by design |
| CLI-AT-2/3 | `CliProcessTests` | |

## CI evidence

- Commit 8ceef9b: all 6 jobs green (CI run 50884492260).
- Commit 0fa67fd (CI run 50887963977): all 6 jobs green. On win-x64, linux-x64 and osx-arm64: 239 tests pass (including the pinned golden digests, all 10 export snapshots and the CLI tree snapshot), and the Native AOT binary reproduces the same three pinned canonical digests, with zero IL warnings. AOT cold start medians (`veyra version`, 20 runs): win 19.8 ms, linux 11.2 ms, osx-arm64 15.1 ms (budget 60 ms).

## Not verified / cannot be verified here (do not read these as passed)
- QA-1/P1-4 expert realism review: human review has not happened. Windows event templates, provider GUIDs, keyword masks, task numbers and
  Sysmon field layouts were written from memory of public documentation without a reference system (the VR items in
  `docs/specifications/telemetry-sources.md` remain open). Treat realism as unreviewed.
- EX-AT-07 (1,000-employee streaming) and CP-AT-06 (anti-repetition metrics on golden runs), CP-AT-07 (temporal validity property tests): not
  implemented; the Phase 1 pack has no templates, catalogs with temporal validity, or blueprint data to measure.
- The memory measurement was done once on win-x64 before the content pack change; the loader reads about 330 dataset rows, so a large change is not expected, but it was not re-measured.

## Deviations from the documents (decisions for review)
1. **Partial content-pack system.** The pack format, loader, validation, digest and lock are implemented per `content-packs.md` for these kinds: `ContentPack`,
   `Dataset` (with provenance, weights, DS-1/DS-6, AR-8), `MisconfigurationCatalog`, `Scenario` (descriptive; `spec.implementation: builtin`) and `QuestionSet`.
   Not implemented: `EnvironmentBlueprint`, `BehaviorProfile`, `PlatformProfile`, `SensorProfile/Posture`, temporal `Catalog`s, `TimeZoneCatalog`, `HolidayCalendar`,
   `AttackCatalog`, `TemplateSet`/`Grammar`, `ActivityProfile`, dependencies/overrides, user packs under `<data dir>/content`, `--content`, JSON schema export per kind,
   the scenario DSL compiler. The three scenarios, the blueprint and behaviors are C# code; the pack supplies their data and text. Dataset licenses are `TBD-by-owner`
   (the repository license is undecided) and dataset weights are rank-based placeholders, not statistics (DS-2 review is open).
   `content validate <folder|.veyrapack>` and `content list|show` work. `content install/remove/pack/schema/explain` do not exist.
2. ~~Export re-simulated~~ Resolved: `CanonicalReader` reads `vcd/1` back and `veyra export` writes from it after an integrity check. `runs regenerate` intentionally re-simulates from `spec.json`.
3. `csv-flat` is one CSV per sink (host and channel), not one per source, so it can stream. Sep writes the platform newline, so CSV output passes through a stream that drops CR to keep LF.
4. The JSON envelope for `veyra.cli/1` is written with `Utf8JsonWriter` (no reflection, AOT-safe) instead of a source-generated
   `CliJsonContext`; the only serializer context is for plain strings. Spectre.Console is used for tables and markup only; there is no live progress (plain lines on stderr).
5. `provenance/` holds `records.jsonl` only (no `actions.jsonl` / `observations.jsonl`). No `world/` snapshot, no `index/workbench.db`, no `evidence/`.
6. Windows model simplifications: no split-token 4624 pairs for administrators (admins get `ElevatedToken` and a 4672); the phone in the lockout
   scenario authenticates NTLM straight to the domain controller (no NPS or Wi-Fi path); Sysmon profile is minimal (events 1, 5, 22); DST
   is handled by the Core time-zone rules but behaviors are scheduled by local clock time. EVTX XML escapes CR as `&#13;` so values survive parsing (4672 `PrivilegeList` contains CRLF).
7. Datasets are small (100 given names, about 100 surnames, 40 browse destinations) and record volume is low (see user guide §9). Anti-repetition metrics AR-1..AR-7 are not measured.
8. CLI scope: generate, export, bundle, validate, runs (list, show, verify, regenerate, delete, reindex, tag), scenario (list, show, test),
   blueprint, content (list, show, validate), settings (list, get, set), doctor, completion, version. Not present: `runs note`, `settings export/import`, `--spec`, `-p/--param`,
   `--posture`, `--noise`, `--evidence`, `--index`, `--tag`, `--from/--to/--source/--host` on export, gzip. `--content`, `--log-level` and `-v` are accepted and ignored.
   Out-of-scope commands (replay, compare, workbench, challenge) are not registered.
9. Exit code 5 is used when a learner bundle fails the leak scan; partial output of a cancelled `generate` is deleted rather than quarantined.
10. `scenario test` runs a 3-day, 12-employee run and checks the validation reports only (no scenario test matrix).
11. Snapshot tests store the line count, the SHA-256 and the first lines of a file rather than whole files, to keep baselines reviewable. A generator change therefore needs `VEYRA_ACCEPT_SNAPSHOTS=1`
    and a regenerated `eng/determinism/golden-digests.txt`.

## Layout added in Phase 1
- `content/packs/veyra.core`: manifest, 9 datasets with provenance, misconfiguration catalog, 3 scenario descriptions with question sets.
- `Veyra.Content.Catalog`: `ContentLoader`, `ContentCatalog`, `EmbeddedContentSource`. `Veyra.Infrastructure.FolderContentSource` for packs on disk.
- `Veyra.Core`: `Simulation`, `World`, `Environment` (small-business generator, `WorldDatasets`), `Observations`, `Platforms.Windows|Network`, `Telemetry`, `Behaviors`,
  `Scenarios` (`RunGenerator`, scenario planner). Core has no data tables of its own; `RunGenerator.Generate` takes `WorldDatasets`.
- `Veyra.Exporters`: `RunOutputWriter`, `CanonicalReader`, format writers. `Veyra.Application.Runs`: `RunService`, `BuiltInContent`, `ValidationCollector`, `ScenarioContent`.
- `Veyra.Infrastructure.Runs`: `DirectoryOutputStore`, `RunCatalog` (SQLite), `RunFolder`, `BundleBuilder`. `Veyra.Cli`: commands.
- `eng/determinism/golden-digests.txt`: pinned canonical digests used by tests and AOT smoke on every OS.

## Notes for whoever continues
- Public API: after adding public types run the build and append the RS0016 symbols to `PublicAPI.Unshipped.txt` (sorted, `LC_ALL=C`).
- Style: IDE0008/IDE0007 disagree by context (`var` when the type is evident from the right side); private static fields need a `_` prefix.
- In Windows PowerShell the AOT link step needs `vswhere.exe` on PATH (`C:\Program Files (x86)\Microsoft Visual Studio\Installer`).
- MSBuild treats `x.en-US.tsv` as a satellite-culture resource; the pack is embedded with `WithCulture="false"`.
- Next steps in order: remaining content kinds and the scenario DSL compiler, anti-repetition metrics and temporal catalogs, volume and dataset breadth, then an expert review of the Windows templates.
