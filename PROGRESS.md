# Phase 1 progress (branch `feat/phase-1`, from `feat/phase-0` 21473af)

Read this first when resuming. Requirements: `docs/roadmap/acceptance-criteria.md` §4.2. User guide: `docs/user-guide/phase-1.md`.

## Status: Phase 1 vertical slice is working end to end; Phase 1 is NOT fully complete (see "Deviations" and "Not verified")

One command generates a fictional small business, one of three scenarios, six sources, the canonical `vcd/1` dataset, seven
export formats in three profiles, learner/instructor bundles, six validation reports, and a SQLite catalog entry:
`veyra generate -s rdp-password-spray --bundle learner --bundle instructor`.

### Verified locally (win-x64, SDK 10.0.405)
- `dotnet build Veyra.slnx -c Release`: 0 warnings, 0 errors. `dotnet test --project tests/Veyra.Tests -c Release`: 181/181 pass
  (includes architecture/layering tests, determinism, pipeline, CLI-process, safety-scan tests).
- Native AOT: `eng/scripts/aot-smoke.ps1 -Rid win-x64` publishes with **zero IL/AOT warnings**, 7.4 MB binary, **cold start
  median 14.9 ms** (`veyra version`, 20 runs; budget 60 ms), and the smoke now also runs `generate` + `validate` under AOT.
- CI run 50881520065 on commit af64f5f: all 6 jobs green (build+test and AOT smoke on win-x64, linux-x64, osx-arm64). AOT cold start median
  (version, 20 runs): win 17.9 ms, linux 9.7 ms, osx-arm64 19.6 ms; smoke runs generate + validate under AOT on all three.
- Determinism: the same spec produces the same canonical digest in two runs, and the AOT binary and the JIT build produce the same
  digest (seed 7, 15 employees, 2 days). Different seeds differ.
- Memory (P1-6/QA-3): 30 days, 60 employees (the Phase 1 maximum), 3 export formats: 233k records, 4.6 s, **peak working set about
  62 MB** (polled, AOT binary), 243 MB on disk. Budget 1.5 GB.
- Safety (P1-7/QA-7): tests scan product code for process start, sockets, HTTP, dynamic code loading, P/Invoke, and scenario code for
  real tool names; the run's `safety` report checks every address and domain in the data.
- P1-3: the three golden runs validate with zero errors (`RunPipelineTests`, seed 11, 12 employees, 3 days; plus manual runs at 20-25 employees).
- P1-9: all six sources are produced and exported (see user guide §4).
- P1-10: user guide written (`docs/user-guide/phase-1.md`).

### Not verified / cannot be verified here (do not read these as passed)
- QA-2/P1-5 determinism matrix across Windows, Linux, macOS and JIT/AOT: only win-x64 JIT vs AOT was compared. Needs CI.
- Cross-OS canonical digest equality (EX-AT-03): not compared; CI only ran the test suite and the AOT smoke per OS.
- QA-1/P1-4 expert realism review: human review has not happened. Windows event templates, provider GUIDs, keyword masks, task numbers and
  Sysmon field layouts were written from memory of public documentation without a reference system (the VR items in
  `docs/specifications/telemetry-sources.md` remain open). Treat realism as unreviewed.
- Spec acceptance tests EX-AT-01 (golden snapshots per format), EX-AT-02 (cross-format value equality), EX-AT-03 (3-OS digests), EX-AT-06
  (XML well-formedness, Zeek header/field counts, CSV round trip) are not implemented as tests. Output was spot-checked by eye only.
  M06-AT/CLI-AT-1 command-tree snapshot is not implemented.
- The memory figure used 60 employees; the specification's 1,000-employee target (EX-AT-07) is out of Phase 1 scope (limit 60).

### Deviations from the documents (decisions for review)
1. **Content is compiled in, not loaded from `veyra.core` packs.** No `content/packs/veyra.core` folder, no YAML scenario DSL compiler, no
   catalogs from data files. Scenarios, datasets (names, internet destinations, image catalog) and questions are C# code. `content list`
   shows the built-in pack; `content validate <path>` returns "not part of Phase 1". `content.lock.json` records the builtin pack.
2. **`export` and `runs regenerate` re-simulate from `spec.json`** instead of reading the canonical dataset back (there is no
   canonical reader yet). Determinism makes the result identical, and the command checks the canonical digest. Per spec the canonical
   dataset is the single source for exports; this is the main architectural gap.
3. `csv-flat` is one CSV per sink (host and channel), not one per source, so it can stream.
4. The JSON envelope for `veyra.cli/1` is written with `Utf8JsonWriter` (no reflection, AOT-safe) instead of a source-generated
   `CliJsonContext`; the only serializer context is for plain strings. Spectre.Console is used for tables and markup only; there is no live progress (plain
   lines on stderr).
5. `provenance/` holds `records.jsonl` only (no `actions.jsonl` / `observations.jsonl`). No `world/` snapshot, no `index/workbench.db`, no `evidence/`.
6. Windows model simplifications: no split-token 4624 pairs for administrators (admins get `ElevatedToken` and a 4672); the phone in the lockout
   scenario authenticates NTLM straight to the domain controller (no NPS or Wi-Fi path); Sysmon profile is minimal (events 1, 5, 22); DST
   is handled by the Core time-zone rules but behaviors are scheduled by local clock time.
7. Datasets are small (about 25 browse destinations, one fictional adversary tool name that never appears in output, 4 intrinsic platform
   endpoints) and record volume is low (see user guide §9). Anti-repetition rules from the content authoring spec are not enforced by tooling.
8. CLI scope: generate, export, bundle, validate, runs (list, show, verify, regenerate, delete, reindex, tag), scenario (list, show, test),
   blueprint, content (list, validate), settings (list, get, set), doctor, completion, version. Not present: `runs note`, `content install/remove/pack/schema/explain`,
   `settings export/import`, `--spec`, `-p/--param`, `--posture`, `--noise`, `--evidence`, `--index`, `--tag`, `--from/--to/--source/--host`
   on export, gzip. `--content`, `--log-level` and `-v` are accepted and ignored. Out-of-scope commands (replay, compare, workbench, challenge) are not registered.
9. Exit code 5 is used when a learner bundle fails the leak scan; partial output of a cancelled `generate` is deleted rather than quarantined.
10. Names: `scenario test` runs a 3-day, 12-employee run and checks the validation reports only (no scenario test matrix).

### Layout added in Phase 1
- `Veyra.Core`: `Simulation` (scheduler, sink buffer, engine), `World`, `Environment` (small-business generator), `Observations`,
  `Platforms.Windows|Network` (action handlers, runtime state), `Telemetry` (router, records, Windows/Zeek/pfSense sensors), `Behaviors`,
  `Scenarios` (`RunGenerator`, scenario planner). Observations, actions and sensors are `internal`; only records and the output port are public.
- `Veyra.Exporters`: `RunOutputWriter` (canonical `vcd/1`, provenance, manifest, all formats), `IOutputStore`.
- `Veyra.Application.Runs`: `RunService`, `ValidationCollector`, `ScenarioContent`.
- `Veyra.Infrastructure.Runs`: `DirectoryOutputStore`, `RunCatalog` (SQLite), `RunFolder` (read/verify), `BundleBuilder`.
- `Veyra.Cli`: commands as listed above.

### Notes for whoever continues
- Public API: after adding public types run the build and append the RS0016 symbols to `PublicAPI.Unshipped.txt` (sorted, `LC_ALL=C`).
- Style: IDE0008/IDE0007 disagree by context (`var` when the type is evident from the right side); private static fields need a `_` prefix.
- In Windows PowerShell the AOT link step needs `vswhere.exe` on PATH (`C:\Program Files (x86)\Microsoft Visual Studio\Installer`).
- Next steps in order: canonical reader and export-from-canonical (deviation 2), YAML pack loader and the `content/packs/veyra.core` pack (deviation 1),
  golden/snapshot tests per format (EX-AT-01/02/06), CLI command-tree snapshot, volume and dataset breadth, then a reference review of Windows templates.
