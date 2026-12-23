# Using Veyra (current CLI)

Veyra generates **synthetic** Windows, DNS and firewall logs for training. Only what exists today is described. Planned (not implemented): GUI, workbench, challenge mode, replay, compare,
Linux/cloud sources, user content packs (`content install`, `--content` for runs). Those commands do not exist.

## Start here (students and experimenters)
After building (section 1) or installing (section 9), two commands are enough:
```powershell
veyra quickstart      # makes a small investigation (preset `password-spray`) in about a second
veyra study           # prints the briefing and the questions
```
Work through the logs in the run's `exports` folder: `cd "$(veyra runs path)"`. The `password-spray` preset includes CSV files that open in a spreadsheet.
Stuck: `veyra study --hints`. Finished: `veyra study --answers` (spoilers).

**Presets** are ready-made settings, so you do not need to know the options:

| Preset | Purpose | Makes |
|---|---|---|
| `minimal` | fastest run | the smallest run: 8 people, 3 days |
| `password-spray` | sign-in case | one investigation, a good first case, with CSV |
| `account-lockouts` | lockout case | why does this account keep locking? |
| `handout-bundles` | ZIPs to share | a run plus a learner ZIP and an instructor ZIP |
| `siem-json` | log ingestion | JSON lines with verbose logging, for your own SIEM or scripts |
| `low-visibility` | limited logging | 40 people, 14 days, default Windows logging only |
| `max-size` | largest run | 60 people, 30 days (about 200 MB) |

```powershell
veyra preset list
veyra preset show siem-json                        # the full command it stands for
veyra quickstart account-lockouts
veyra generate --preset password-spray --employees 20  # your options override the preset
veyra preset save my-lab --description "My setup"  # save the settings of the last run
veyra preset save my-lab-fixed --keep-seed         # also keep the seed: always the same data
veyra preset delete my-lab
```
A saved preset keeps scenario, size, days, posture, parameters and export formats, but not the start date or bundles. Saved presets are in `presets.json` in the data directory.

## 1. Prerequisites and build
- .NET SDK 10.0.405 (pinned in `global.json`), Git. For the Native AOT binary on Windows: Visual Studio C++ build tools.
```powershell
git clone https://github.com/vylera/Veyra.git; cd Veyra
git checkout feat/phase-1
dotnet build Veyra.slnx -c Release
```
Run from source: `dotnet run -c Release --project src/Veyra.Cli -- <command>`. Or use the built `src\Veyra.Cli\bin\Release\net11.0\veyra.exe`. Optional AOT build:
```powershell
$env:PATH = "C:\Program Files (x86)\Microsoft Visual Studio\Installer;" + $env:PATH
./eng/scripts/aot-smoke.ps1 -Rid win-x64     # writes artifacts\aot\win-x64\veyra.exe
```
Examples assume `veyra` is an alias for the executable: `Set-Alias veyra .\src\Veyra.Cli\bin\Release\net11.0\veyra.exe` (after `dotnet build`) or `.\artifacts\aot\win-x64\veyra.exe` (AOT build).

## 2. Commands
`veyra --help` and `veyra <command> --help` list everything. Top level: `quickstart`, `preset` (list, show, save, delete), `study`, `generate` (alias `gen`), `export`, `bundle`, `validate`, `runs` (list, show, path, verify, regenerate, delete, reindex, tag),
`scenario` (list, show, test), `blueprint` (list, show), `content` (list, show, validate, explain, pack, schema export), `settings` (list, get, set), `doctor`, `completion`, `version`.
Global options: `--data-dir`, `--output text|json`, `--progress`, `--no-color`, `--no-input`, `--yes`, `-q`, `-v`, `--log-level`. With `--output json` stdout holds one JSON document.
Exit codes: 0 ok, 1 failed, 2 usage, 3 validation failed, 4 not found, 5 refused by a safety rule.

## 3. Pick a scenario
```powershell
veyra blueprint list
veyra scenario list
veyra scenario show rdp-password-spray
veyra scenario show rdp-password-spray --instructor   # shows the answer
```
Scenarios: `rdp-password-spray` (malicious), `stale-mobile-lockouts` (benign twin), `admin-discovery-troubleshooting` (benign false positive).

## 4. Generate and reproduce
```powershell
veyra generate -s rdp-password-spray --seed 42 --employees 25 --days 7
veyra generate -s rdp-password-spray --seed 42 --days 7 --posture windows-default -p nights=3
veyra generate -s admin-discovery-troubleshooting --seed 7 --bundle learner --bundle instructor
veyra generate -s rdp-password-spray --dry-run
```
`--dry-run` prints a plan with a rough record estimate (within about a third of the actual count for the built-in presets) and writes nothing.
Options: `--employees` 8-60, `--days` 1-30 (default 7; the spray needs about 6), `--warm-up-days`, `--start`, `--seed`, `--posture`, `-p name=value`, `--export profile:format`, `--bundle`, `--name`, `--allow-projected-versions`, `--natural-days`.
The same seed and options give identical output. Check:
```powershell
veyra runs regenerate last       # re-simulates from spec.json, compares digests, and creates a NEW run (it becomes `last`)
veyra scenario test rdp-password-spray   # runs the scenario's test matrix
```

## 5. Export
Formats: evtx-xml, winlog-jsonl, csv-flat, syslog-file, zeek-tsv, zeek-json, vcd-jsonl. Profiles: native, enriched, instructor.
```powershell
veyra export last --profile enriched --format winlog-jsonl --format zeek-json --out .\enriched
veyra bundle last --kind learner
```
`export --out <dir>` writes `<dir>\exports\<profile>\<format>\...`.

## 6. Inspect the output
```powershell
veyra runs list; veyra runs show last
veyra validate last; veyra runs verify last
```
Run folder (under the data directory, default `%LOCALAPPDATA%\Veyra\runs\`): `run.json`, `spec.json`, `content.lock.json`, `learner\briefing.md`, `learner\questions.json`, `instructor\answer-key.json`,
`instructor\timeline.md`, `telemetry\canonical\`, `exports\<profile>\<format>\`, `validation\*.json`. Open exports with any text tool, e.g. `Get-Content exports\native\syslog-file\*\filter.log -TotalCount 5`.

## 7. Validate content packs
```powershell
veyra content validate                 # built-in pack
veyra content validate .\my-pack       # folder or .veyrapack
veyra content explain VY1220
veyra content pack .\my-pack --out my-pack.veyrapack
veyra content schema export --out schemas
```
Runs always use the built-in `veyra.core` pack.

## 8. Troubleshooting
- `VY3105` scenario does not fit the window: use `--days 7` or more.
- `VY3104` posture cannot observe a required expectation: use `baseline-recommended` or `verbose-lab`.
- `VY2101` window past the catalog horizon: choose an earlier `--start` or `--allow-projected-versions`.
- `VY3102` bad `-p` parameter: see `veyra scenario show <id>`.
- `VY2020` `--content` cannot be used with `generate`.
- AOT build fails with `vswhere.exe` not recognized: add the Installer folder to PATH (section 1).
- Run not found: `veyra runs reindex`. Exit 3: read the diagnostics; `veyra content explain <code>` explains codes.
More: `docs/user-guide/phase-1.md`, `PROGRESS.md`.

## 9. Install and uninstall (Windows, current user, no administrator rights)
Build first (section 1). Then, from the repository root in PowerShell:
```powershell
.\scripts\install.ps1 -WhatIf -Verbose     # preview; changes nothing
.\scripts\install.ps1                      # installs to %LOCALAPPDATA%\Programs\Veyra and adds it to your user PATH
# open a NEW terminal, then:
veyra version
```
Options: `-Source <path to veyra.exe>` (default: `artifacts\aot\win-x64\veyra.exe`, else the Release build; the executable's folder is copied), `-InstallDir <folder>`.
Running it again upgrades or repairs the installation (the PATH entry is never duplicated). The installer writes `.veyra-install.json` listing the files it installed.
The executable is verified (`veyra version`) before the PATH is changed; a failed fresh install is rolled back.
Your data (`%LOCALAPPDATA%\Veyra`: runs, catalog, settings) is never touched by either script.
```powershell
.\scripts\uninstall.ps1 -WhatIf            # preview
.\scripts\uninstall.ps1                    # removes only the files in the manifest and only Veyra's PATH entry
```
Example output:
```
VEYRA INSTALLATION SUMMARY
----------------------------------------
Status:              SUCCESS
Version:             0.1.0-phase1
Installation:        C:\Users\you\AppData\Local\Programs\Veyra
Existing install:    No
Files installed:     28
Data installed:      3.8 MB
PATH updated:        Yes
Executable verified: Yes
Warnings:            1
Errors:              0
Duration:            0.92 seconds
----------------------------------------
WARNING: Open a new terminal for the PATH change to take effect.
```
Status is SUCCESS (exit 0), PARTIAL (exit 2, for example files you added to the install folder were left in place) or FAILED (exit 1). The `.exe` from the plain Release build needs its sibling `.dll` files; the installer copies them.

PATH troubleshooting:
- `veyra` not recognized: open a new terminal; check `[Environment]::GetEnvironmentVariable('Path','User') -split ';' | Select-String Veyra`.
- Execution policy blocks the script: `powershell -ExecutionPolicy Bypass -File .\scripts\install.ps1` (applies to that run only).
- Two installs: `Get-Command veyra -All` shows which one wins; uninstall the one you don't want with `-InstallDir`.
- Script self-test (temporary folders and a fake PATH file; your real PATH is untouched): `pwsh -File scripts\tests\Test-InstallScripts.ps1`.
