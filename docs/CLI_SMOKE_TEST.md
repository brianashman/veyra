# CLI smoke test (Phase 1, first-time user walkthrough)

Date: 2026-12-21. Build: Release JIT executable (`src\Veyra.Cli\bin\Release\net10.0\veyra.exe`), commit 7de69f7, Windows 11, Git Bash, fresh temporary `--data-dir`. Followed `docs/USAGE.md`. No implementation code was changed.

| Step | Command | Expected | Actual |
|---|---|---|---|
| Version | `veyra version` | prints version, exit 0 | `veyra 0.1.0-phase1 (generator epoch 1) on .NET 10.0.16`, exit 0 |
| List scenarios | `veyra scenario list` | three scenarios | table shown; names and titles wrap and truncate in a narrow terminal |
| Generate | `veyra generate -s rdp-password-spray --seed 42 --employees 25 --days 7` | run folder, 0 validation errors | 29,316 records in 0.8 s, 0 errors, exit 0 |
| List runs | `veyra runs list` | one run | listed; run id and columns wrap |
| Export | `veyra export last --profile enriched --format winlog-jsonl --format zeek-json --out <dir>` | files under `<dir>` | exported 29,316 records, digest matches; files are in `<dir>\exports\enriched\...` |
| Validate | `veyra validate last` | all reports pass | integrity, correlation (12 checks), pivots, realism, safety all 0 errors |
| Reproduce | `veyra runs regenerate last` | same digest | "canonical digest matches the original"; **it creates a second run** |
| Dry run | `veyra generate -s rdp-password-spray --dry-run` | plan only | printed plan, "about 157,500 records (rough)", wrote nothing |
| Bundle | `veyra bundle last --kind learner` | zip | 113 entries; `last` was now the regenerated run |
| Content | `veyra content validate`, `content explain VY1220` | valid; text | valid, 0 diagnostics; explanation printed |
| Scenario test | `veyra scenario test stale-mobile-lockouts` | all pass | 4 of 4 cases passed |
| Inspect | `ls` run folder, `briefing.md`, `filter.log` | expected files | all present; briefing and pfSense lines look as documented |

## Failures
None. Every command exited 0 with the expected output.

## Documentation problems found (fixed in `docs/USAGE.md`)
1. `runs regenerate` was described as only "compares digests"; it creates a new run, which then becomes `last`.
2. The dry-run record estimate is rough (157,500 estimated versus 29,316 actual); the guide did not say so.
3. `export --out` layout was not explained (`exports\<profile>\<format>` is created under the folder).
4. `veyra` alias instructions assumed the AOT build; the first-time path (`dotnet build`, then the built exe) was not spelled out.

## Usability improvements recommended (not implemented)
- Tables truncate and wrap run ids, paths and scenario names on terminals under about 100 columns; print paths and ids without wrapping, or widen columns.
- `runs regenerate` should say it created a new run and offer to delete the original.
- Make the `--dry-run` estimate closer to actual or label it "upper bound".
- Print the exact output folder of `export` on one line.
- Show which scenarios need which minimum `--days` in `scenario list`.
