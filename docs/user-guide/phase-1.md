# Veyra Phase 1 user guide

Veyra generates **synthetic** Windows, DNS and firewall logs for defensive training: a fictional small business, a
scenario (an attack or a harmless look-alike), and the answer key that explains it. Everything is fictional.
Addresses are private or reserved documentation ranges, nothing is ever executed or sent anywhere, and the tool contains no
malware, exploit or payload code.

Phase 1 covers one blueprint (`veyra.core/small-business`), three scenarios, six sources, seven export formats and
three export profiles. Replay, comparison, workbench, challenge mode, evidence collection, Linux and cloud sources
come in later phases.

## 1. Install and check

Build once (SDK 10.0.405, see `global.json`) and publish the Native AOT binary:

```powershell
./eng/scripts/aot-smoke.ps1 -Rid win-x64      # Linux/macOS: ./eng/scripts/aot-smoke.sh <rid>
./artifacts/aot/win-x64/veyra.exe doctor
```

Or run from source with `dotnet run --project src/Veyra.Cli -- <command>`. Every example below assumes `veyra` is on your path.

All commands accept `--data-dir <path>` (default: `%LOCALAPPDATA%\Veyra`, or `~/.local/share/Veyra`), `--output text|json`,
`--no-color`, `--no-input`, `--yes`, `-q`. With `--output json` the only thing on standard output is one `veyra.cli/1`
document; progress goes to standard error. Exit codes: 0 success, 1 failure, 2 usage error, 3 validation failed,
4 not found, 5 refused by a safety rule, 130 cancelled.

## 2. The scenarios

```powershell
veyra scenario list
veyra scenario show rdp-password-spray            # no spoilers
veyra scenario show rdp-password-spray --instructor
```

| Scenario | What the data shows | Kind |
|---|---|---|
| `rdp-password-spray` | A source on the Internet tries a few password patterns across many accounts through the exposed RDP forward, one weak account falls, and the operator comes back and runs discovery commands | Malicious |
| `stale-mobile-lockouts` | A phone with an old password keeps authenticating, the account locks again and again, the help desk unlocks it | Benign twin |
| `admin-discovery-troubleshooting` | An administrator connects to the remote desktop server from their own workstation and runs `ipconfig`, `nltest`, `net user /domain` and similar | Benign false positive |

Every run also contains ordinary activity so that nothing stands out by being the only thing there: employee workdays,
web browsing (DNS), background update and time-sync lookups, a remote worker on the same exposed RDP service, Internet scanners
hitting the firewall, typos, and weekly reboots.

## 3. Generate a run

```powershell
veyra generate -s rdp-password-spray --seed 3141592653 --days 3 --employees 25 --bundle learner --bundle instructor
```

| Option | Default | Meaning |
|---|---|---|
| `-s, --scenario` | required | One of the scenarios above (`veyra.core/` prefix optional) |
| `--employees` | 25 | 8 to 60 |
| `--days` / `--warm-up-days` | 3 / 3 | Window length (1 to 30) and simulated days before the window. Warm-up days are discarded from the output, but they make record IDs, sessions and DNS caches start from a lived-in state |
| `--start` | 2026-03-02 | First day of the window, local to the organization (America/Chicago) |
| `--seed` | random | The same seed and options always give byte-identical canonical output. The seed is printed and stored |
| `--export profile:format` | `native:evtx-xml`, `native:zeek-tsv`, `native:syslog-file` | Repeatable, one profile per run |
| `--bundle learner\|instructor` | none | Build ZIP bundles after validation |
| `--dry-run` | | Print a plan and a rough estimate, write nothing |

Output lands in `<data-dir>/runs/<yyyyMMdd-HHmm>-small-business-<scenario>-<id>/`.

```
run.json  spec.json  content.lock.json  SYNTHETIC-DATA-NOTICE.txt
learner/        briefing.md, questions.json
instructor/     answer-key.json, timeline.md, misconfigurations.json
telemetry/canonical/    manifest.json, sinks/*.vcd.jsonl, provenance/records.jsonl
exports/<profile>/<format>/...
validation/     schema, correlation, pivots, scenario, realism, safety (.json)
```

## 4. Sources and formats

| Source | Written as |
|---|---|
| `windows.security`, `windows.sysmon`, `windows.terminalservices`, `windows.system` | `evtx-xml` (one file per host and channel, `<Events>` root), `winlog-jsonl` (ECS-aligned), `csv-flat` |
| `dns.zeek` | `zeek-tsv` (full header block), `zeek-json`, `csv-flat` |
| `firewall.pfsense` | `syslog-file` (RFC 3164, `filterlog` CSV, device local time), `csv-flat` |

`vcd-jsonl` is the canonical dataset itself and is always written under `telemetry/canonical`.

Profiles: `native` (no Veyra fields), `enriched` (adds `veyra.record_id` and `veyra.sink` to JSON, CSV and XML so you can
cite records from the answer key, never labels), `instructor` (native exports for the instructor; provenance and labels are always kept in
`telemetry/canonical/provenance` and `instructor/`, never in exports).

```powershell
veyra export last --profile enriched --format winlog-jsonl --format zeek-json --out ./enriched
```

`export` re-derives the telemetry from the run's locked `spec.json` and checks that the canonical digest equals the original.

## 5. Learner workflow

1. The instructor gives you the learner bundle (`veyra bundle <run> --kind learner`) or the `exports/` and `learner/` folders.
2. Read `learner/briefing.md`. Load the logs into your tools (or just grep them). Host clocks are skewed by up to two seconds,
   so line up events by the firewall and DNS logs as well as host time.
3. Answer `learner/questions.json`. Say which records support each answer. Some activity is unusual but harmless:
   explain why you would escalate, or why you would not.

The learner bundle contains the notice, briefing, questions, exports and nothing else. It never includes the specification,
provenance, labels, the answer key or the world model. `veyra bundle` scans every learner bundle before keeping it and refuses (exit 5) if it finds any.

## 6. Instructor workflow

1. Generate with `--bundle learner --bundle instructor` and hand out the learner bundle.
2. `instructor/answer-key.json` lists the facts and, for every question, the answer plus the first and last record IDs of the scenario
   step that proves it (record IDs such as `r-000004-0000060965` are also in the `enriched` profile). `timeline.md` and
   `misconfigurations.json` explain the story and what made it possible.
3. Compare the spray run with the two benign scenarios generated from the same seed: the look-alikes share commands and lockout patterns
   but differ in source address, time, account and root cause.

## 7. Validate and verify

```powershell
veyra validate last        # integrity (digests) plus the six stored reports; exit 3 on any error
veyra runs verify last     # digests only
veyra runs regenerate last # re-simulate from spec.json and compare canonical digests
```

Reports: `schema` (ordering, sequences, required fields), `correlation` (unique logon IDs), `pivots` (the attacking address appears in both the
firewall and Windows logs), `scenario` (the scenario produced what it promises: malicious activity only in the malicious scenario),
`realism` (rates and failure shares, warnings only), `safety` (only private and documentation address ranges, only synthetic or
platform-intrinsic domain names, no credential material).

## 8. Manage runs

```powershell
veyra runs list [--scenario rdp-password-spray]
veyra runs show last
veyra runs tag last drill-1
veyra runs reindex                     # rebuild catalog.db from run folders
veyra runs delete <run> --yes          # asks first without --yes
```

`<run>` is a run ID, a unique ID prefix, a folder name or path, or `last`.

Other commands: `blueprint list|show`, `content list|validate`, `settings list|get|set`, `doctor`, `completion bash|zsh|fish|pwsh`, `version`.

## 9. Content packs

World data, scenario texts, questions and the misconfiguration catalog come from the built-in `veyra.core` pack (`content/packs/veyra.core`).
A pack is a folder or `.veyrapack` ZIP of YAML and TSV files with provenance, validated before use (LF only, no anchors or tags, weights, banned placeholder words).

```powershell
veyra content list
veyra content show veyra.core/surnames.en-US
veyra content validate                # the built-in pack
veyra content validate .\my-pack      # a folder or .veyrapack file
```

Every run records the pack digest in `content.lock.json`; `veyra runs regenerate` refuses to run (VY1412) if the pack in this build differs from the locked one.
Phase 1 cannot load user packs into a run yet, and the scenarios and blueprint behavior are code, not data.

## 10. Known limits of Phase 1

See `PROGRESS.md` for the full list. The important ones for users: there is one blueprint, no scenario parameters beyond those listed above, volumes are modest (about
100 to 300 records per employee-day), and Windows event field layouts were written from the public documentation without access to a
reference system, so an expert should review them before this data is used in a formal course.
