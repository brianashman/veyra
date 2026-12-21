# Handoff (Phase 1, branch `feat/phase-1`)

Read `PROGRESS.md` first; it has the acceptance map, measurements and deviations.

## Decision recorded
P1-6 throughput is **deferred to the reference machine (NVMe, 8+ performance cores). It is not waived.** Memory is verified (max 486 MB at 1,000 employees x 30 days, limit 1.5 GB).
Run on that machine: `dotnet run -c Release --project benchmarks/Veyra.Benchmarks -- scale --employees 1000 --days 30` (add `--mode engine` for the engine alone, `--formats evtx-xml` for one export).
Targets: engine >= 300,000 obs/s; canonical plus one export >= 150,000 records/s. Local results: engine 271k-485k/s; end to end with disk 54k-85k/s; 149.6k/s with no disk writes.

## Remaining Phase 1 blockers
1. QA-1 expert realism review (P1-4): package in `docs/review/qa-1/`; needs a human reviewer who did not build the sources.
2. P1-6 throughput measurement on the reference machine (above).
3. VR items all Open, so no source is labeled verified (P1-9) until verified or the owner accepts named sources as preview.
4. Spec tests not done or partial: EC-AT-03, EC-AT-04, EC-AT-07 (needs Phase 2 compare), M02-AT-4, M02-AT-5, M03-AT-2, M03-AT-4, help-text snapshots (M06-AT-2), exit codes 1/5/130 untested; about 19 of ~30 Phase 1 correlation invariants not implemented (COR-002/004/010/014/016/024/025/030/040-044/050-052/070).
5. Realism gaps found in the review package: thin DC Security background, sparse System log, Zeek DNS only A/AAAA NOERROR.
6. Owner decisions pending: repository and content licenses (`TBD-by-owner`); real name/destination frequency data (needs permission to download and a license).
7. Not implemented by scope: user packs, `--content` for runs, dependencies/overrides, `content install|remove`.

## Practical notes
- After changing generator output run `eng/scripts/regenerate-goldens.sh` and review the digest diff.
- Public API files need RS0016 symbols appended (sorted with `LC_ALL=C`).
- AOT link on Windows needs `vswhere.exe` on PATH.
- Last green CI: run 50907240358 (commit a358d72), 421 tests, 6/6 jobs.
