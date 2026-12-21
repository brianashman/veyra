# CLI Command Structure

| | |
|---|---|
| Status | Proposed |
| Deliverable | 8. CLI command structure |
| Owner | AG-14 CLI |
| Decisions | [ADR-0008](../adr/0008-cli-command-parsing.md) (System.CommandLine), [ADR-0009](../adr/0009-cli-presentation.md) (Spectre.Console), [ADR-0010](../adr/0010-json-source-generation.md) |
| Module | [M06](../specifications/module-specifications.md#m06-cli) |

---

## 1. Principles

1. **One application layer.** Every command calls an Application service from
   [module specifications §0](../specifications/module-specifications.md#0-application-service-facade-shared-by-cli-and-gui).
   The CLI holds no business rules.
2. **Scriptable first, beautiful second, never at odds.** Results go to standard output.
   Progress and diagnostics go to standard error. `--output json` gives a stable,
   versioned contract. The human output uses Spectre.Console tables, trees, and live progress
   only when standard output is an interactive terminal.
3. **Noun groups plus top-level verbs.** The main flows are verbs (`generate`, `export`,
   `replay`, `compare`, `validate`). Management lives under nouns (`runs`, `content`,
   `scenario`, `workbench`, `challenge`, `settings`).
4. **Safe by default.** Destructive actions confirm (or require `--yes`). Network
   destinations are explicit. Nothing generated is ever executed.
5. **Native AOT.** No reflection-based binding, no dynamic code, zero trim or AOT warnings.

## 2. Global options

| Option | Env variable | Meaning |
|---|---|---|
| `--data-dir <path>` | `VEYRA_DATA_DIR` | Data directory ([architecture §9.5](01-architecture-overview.md#95-configuration-and-data-locations)) |
| `--content <path>` (repeatable) | `VEYRA_CONTENT_PATH` (path list) | Extra content packs for this invocation |
| `--output text\|json` | `VEYRA_OUTPUT` | Result format. Default `text` |
| `--progress auto\|plain\|json\|none` | | Progress rendering on standard error. `auto` uses live rendering on a terminal and plain lines otherwise |
| `--no-color` | `NO_COLOR` | Disables ANSI color |
| `--no-input` | `VEYRA_NO_INPUT` | Never prompts. Missing required values are usage errors |
| `--yes` | | Confirms destructive actions without prompting |
| `-v`, `--verbose` / `-q`, `--quiet` | | More or less human output |
| `--log-level <level>` | `VEYRA_LOG_LEVEL` | Operational log level (file only) |

Precedence: command-line option > environment variable > `settings.json` > built-in default.

## 3. Command tree

```
veyra
├── generate                     Plan and run a generation (alias: gen)
├── export <run>                 Export a run in formats and profiles
├── bundle <run>                 Create a learner or instructor bundle
├── replay <run>                 Replay a run to a target
├── compare <run-a> <run-b>      Compare two runs
├── validate <run>               Re-run validation on a run
├── runs
│   ├── list                     List runs (filters: --tag, --blueprint, --scenario, --status, --since)
│   ├── show <run>               Run details: spec, statistics, validation, outputs
│   ├── tag <run> <tag>...       Add tags (--remove to remove)
│   ├── note <run> <text>        Add a note
│   ├── verify <run>             Recompute digests and compare with the manifest
│   ├── regenerate <run>         Generate again from the locked spec and content
│   ├── delete <run>...          Delete runs (confirmation required)
│   └── reindex                  Rebuild the catalog from run folders
├── content
│   ├── list                     Installed packs and items (--kind)
│   ├── show <id>                Describe one content item
│   ├── validate [<path>]        Validate packs or a folder
│   ├── install <pack>           Install a folder or .veyrapack into the data directory
│   ├── remove <id>@<version>    Remove an installed pack
│   ├── pack <folder>            Build a .veyrapack (--out)
│   ├── schema export            Export JSON Schemas (--out)
│   └── explain <code>           Explain a diagnostic code
├── blueprint
│   ├── list
│   └── show <id>                Parameters, distinguishing features, supported scenarios
├── scenario
│   ├── list                     Filters: --family, --difficulty, --blueprint
│   ├── show <id>                Briefing, compatibility, parameters (no spoilers by default; --instructor)
│   └── test <id>                Run the scenario's test matrix
├── workbench
│   ├── index <run>              Build or rebuild the index
│   ├── query <run> <query>      Query (--limit, --columns, --from, --to)
│   ├── record <run> <record-id> Show one record (native and parsed views)
│   ├── pivot <run> <record-id>  List related records through observable keys
│   └── detect <run>             Run scenario and saved detections
├── challenge
│   ├── start <run>              Start a challenge (--mode guided|challenge)
│   ├── status                   Current questions, answers, score
│   ├── answer <question> <value>
│   ├── hint <question>
│   └── submit
├── settings
│   ├── list | get <key> | set <key> <value>
│   └── export | import <file>   Includes catalog annotations (tags, notes, progress)
├── doctor                       Check environment, data directory, content, SQLite, terminal
├── completion <shell>           Print a completion script (bash, zsh, fish, pwsh)
└── version                      Version, GeneratorEpoch, content API, runtime (also --version)
```

`<run>` accepts a run ID, a unique ID prefix, a run name, a folder path, or `last`.

## 4. Primary commands

### 4.1 `veyra generate`

| Option | Meaning |
|---|---|
| `--spec <file>` | A full run specification (JSON or YAML). Options below override its fields |
| `-b`, `--blueprint <id>` | Environment blueprint |
| `-s`, `--scenario <id>` (repeatable) | Scenarios to include |
| `-p`, `--param <scope.key=value>` (repeatable) | Blueprint or scenario parameters, for example `blueprint.employees=40`, `rdp-password-spray.nights=3` |
| `--start <date or instant>` / `--days <n>` / `--warm-up-days <n>` | Window |
| `--posture <id>` | Sensor posture |
| `--noise low\|realistic\|high` | Benign-suspicious density |
| `--seed <uint64>` | Seed. Random if omitted (shown in the output and stored in `spec.json`) |
| `--export <profile:format>` (repeatable) | For example `native:evtx-xml`, `native:zeek-tsv` |
| `--evidence none\|triage\|full` | Evidence collection |
| `--bundle learner\|instructor` (repeatable) | Bundles to build after validation |
| `--index` | Build the workbench index |
| `--name <text>`, `--tag <tag>` | Catalog metadata |
| `--dry-run` | Plan only: resolve content, check compatibility, print estimates (records, size, time) |
| `--allow-projected-versions` | Allow windows beyond catalog horizons ([content packs §7](../specifications/content-packs.md#7-catalogs-with-temporal-validity)) |

Interactive behavior: on a terminal without `--no-input`, a missing blueprint or scenario
opens a selection prompt. Scripts should pass `--no-input`.

### 4.2 `veyra export <run>`

`--profile native|siem-jsonl|enriched|instructor`, `--format <id>` (repeatable),
`--source <id>` (repeatable), `--host <name>` (repeatable), `--from`/`--to` (recorded time),
`--out <dir>` (default: inside the run folder), `--compress gzip`.

### 4.3 `veyra replay <run>`

| Option | Meaning |
|---|---|
| `--target <uri>` (required) | `file:<path>`, `stdout`, `syslog+udp://host:514`, `syslog+tcp://host:601`, `syslog+tls://host:6514`, `https://host/path` |
| `--framing rfc5424\|rfc3164` | Syslog framing |
| `--http-preset <name>` | JSON batching preset for HTTP collectors |
| `--speed <factor>\|max` | Pacing. `1` is real time |
| `--rebase none\|now\|<instant>` | Timestamp rebasing |
| `--source`, `--host`, `--from`, `--to` | Selection |
| `--loop` | Restart at the end |
| `--max-rate <n>` | Records per second ceiling (default 50,000) |
| `--allow-public-target` | Required for destinations outside loopback and private ranges |
| `--insecure-skip-tls-verify` | Disables certificate validation, with a warning |

Credentials come from `VEYRA_REPLAY_TOKEN` or the OS credential store (`--credential <name>`).

### 4.4 `veyra compare <run-a> <run-b>`

`--sections spec,lock,volume,expectations,validation,alignment` and `--output text|json|markdown`.

## 5. Output

### 5.1 Human output (examples)

```text
$ veyra generate -b veyra.core/small-business -s veyra.core/rdp-password-spray --days 7 --seed 3141592653

 Plan   small-business · 24 people · 31 hosts · America/Chicago
        rdp-password-spray v1.0.0 (difficulty 2, family password-spraying)
        window 2026-03-02 → 2026-03-09 (+3 days warm-up) · posture baseline-recommended

 ✔ Resolve content            veyra.core 0.1.0
 ✔ Generate world             24 people · 156 accounts · 31 hosts · 7 subnets     0.4 s
 ✔ Compile scenarios          bindings: target HV-RDS-01 · victim maria.lopez      0.0 s
 ⠴ Simulate                   ████████████████░░░░░░░░  day 5 of 10 · 1.21 M records   41 s
   Write canonical + exports  evtx-xml · zeek-tsv · syslog-file
   Validate                   schema · correlation · scenario · safety
```

```text
$ veyra runs list --since 7d

  Name                          Blueprint        Scenarios             Window        Status     Validation
  Spray drill, week 1           small-business   rdp-password-spray    7 d (Mar 2)   Completed  ✔ 0 errors · 2 warnings
  Baseline, March               small-business   —                     14 d (Mar 2)  Completed  ✔ clean
  Lateral movement trial        hybrid-ad-ent…   smb-service-lateral…  3 d (Apr 7)   Failed     ✖ VY3104
```

Status words are always shown with symbols, so color is never the only signal.

### 5.2 JSON output (`veyra.cli/1`)

Every command with `--output json` writes exactly one JSON document to standard output:

```json
{
  "schema": "veyra.cli/1",
  "command": "runs list",
  "ok": true,
  "data": {
    "runs": [
      {
        "id": "01KQ7F3A9C0V5W2Y8T6R4M1N3B",
        "name": "Spray drill, week 1",
        "blueprint": "veyra.core/small-business",
        "scenarios": ["veyra.core/rdp-password-spray"],
        "status": "Completed",
        "validation": { "errors": 0, "warnings": 2 }
      }
    ]
  },
  "diagnostics": []
}
```

Diagnostics use one shape everywhere: `{ "code": "VY1220", "severity": "error", "message":
"…", "location": { "pack": "…", "file": "…", "line": 12, "column": 9 }, "help": "…" }`.
With `--progress json`, progress events are JSON lines on standard error:
`{"schema":"veyra.progress/1","stage":"simulate","fraction":0.52,"simulatedTime":"…","records":1210331}`.

JSON contracts are additive within `veyra.cli/1`. Schemas are published with
`veyra content schema export --cli`.

## 6. Exit codes

| Code | Meaning |
|---|---|
| 0 | Success (warnings allowed) |
| 1 | Operation failed (unexpected error, I/O failure) |
| 2 | Usage error (invalid arguments, missing input with `--no-input`) |
| 3 | Validation failed (content diagnostics, run validation errors, scenario test failures) |
| 4 | Not found (run, content item, file) |
| 5 | Refused by a safety rule (for example a public replay target without `--allow-public-target`) |
| 130 | Cancelled by the user (Ctrl+C) |

## 7. Interaction rules

| Situation | Behavior |
|---|---|
| Ctrl+C once | Graceful cancellation within 1 s. Partial outputs go to quarantine per settings. Exit code 130 |
| Ctrl+C twice | Immediate exit |
| Output redirected | No live rendering, no color, no prompts |
| Narrow terminal | Tables drop low-priority columns before wrapping |
| Long operations | Live progress per pipeline stage with counts and simulated time. No fake ETA until 5% complete |

## 8. Implementation structure

```
src/Veyra.Cli/
├── Program.cs                 # builds the host via Infrastructure's composition helper, runs the root command
├── Commands/                  # one static class per command group; builds System.CommandLine Commands and actions
├── Rendering/                 # Spectre.Console renderers per result type; plain-text fallbacks
├── Json/                      # CliJsonContext: source-generated JsonSerializerContext for all output DTOs
├── Progress/                  # live, plain, and JSON progress reporters
└── Completion/                # completion script generation from the command tree
```

- Parsing uses System.CommandLine 2.0 (`RootCommand`, `Command`, `Option<T>`,
  `Argument<T>`, `SetAction`). Option values are read with `ParseResult.GetValue`.
  No reflection-based model binding exists in 2.0, which is why it was chosen
  ([ADR-0008](../adr/0008-cli-command-parsing.md)).
- Spectre.Console usage is limited to `AnsiConsole`, `Table`, `Tree`, `Panel`, `Rule`,
  `Markup`, `Progress`, `Status`, `SelectionPrompt`, and `ConfirmationPrompt`. Spectre.Console.Cli
  and Spectre.Console.Json are not referenced ([ADR-0009](../adr/0009-cli-presentation.md)).
  Whether each widget is AOT-safe is confirmed in the Phase 0 spike.
- All markup passes through `Markup.Escape` for content-derived strings. Generated content may
  contain square brackets.

## 9. Acceptance tests

M06-AT-1 to M06-AT-6 ([module specifications M06](../specifications/module-specifications.md#m06-cli)), plus:

| ID | Test |
|---|---|
| CLI-AT-1 | Every command and option in §3 exists with the documented names, aliases, and defaults (command-tree snapshot) |
| CLI-AT-2 | `--output json` is the only thing on standard output for every command. Progress never pollutes it |
| CLI-AT-3 | `--no-input` never blocks waiting for input |
| CLI-AT-4 | Content-derived strings containing markup characters render literally |
| CLI-AT-5 | Precedence of options, environment variables, and settings matches §2 |
