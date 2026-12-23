# Veyra

[![CI](https://github.com/vylera/Veyra/actions/workflows/ci.yml/badge.svg?branch=feat/phase-1)](https://github.com/vylera/Veyra/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Part of the V Suite by Vylera: [Veyra Labs](https://github.com/vylera/veyra-labs), Veyra, [Vyko SDK](https://github.com/vylera/vyko-sdk) and
[Vyko Lang](https://github.com/vylera/vyko-lang).

**A complete, solvable cyber investigation in 0.3 seconds. No lab, no servers, no real data.**

Veyra simulates a small company, runs an attack (or a convincing false alarm) through it, and writes
the logs its Windows machines, DNS sensor and firewall would have recorded. You get the evidence, a
briefing, questions, hints and a separate answer key, from one 10 MB executable.

```powershell
veyra quickstart      # simulate a company and an incident
veyra study           # read the briefing and start investigating
```

| **20 ms** | **0.3 s** | **265,682** | **57 MB** | **100%** |
|:---:|:---:|:---:|:---:|:---:|
| to start | for a full investigation | records from the largest run, in under 5 s | peak memory for a run that size | repeatable: same seed, same bytes |

> **Early development.** The command-line tool works today, with one company type and three scenarios.
> There is no packaged release or desktop app yet, and no expert has reviewed the realism of the logs.
> [Current status](#status)

## One sign-in, four witnesses

Veyra does not fill in random log lines. It simulates people, computers and sessions, and every record
comes from something that happened. So the evidence agrees across sources, and you can follow it.

This is an intruder in a real run (`veyra generate --preset password-spray --seed 42`), shortened to the key fields:

| Time (UTC) | Source | What it recorded |
|---|---|---|
| 07:09:42 | pfSense firewall | `198.51.100.14` → `10.20.1.15`, port `3389`, **pass** |
| 07:09:47 | Windows Security 4624 | `yuki.banerjee` signs in remotely from `198.51.100.14`, logon ID **`0x9d9f6d`** |
| 07:09:47 | Terminal Services 21 | the same user and address open session **`7`** |
| 07:10:33 | Sysmon 1 | `whoami /all` runs in session **`7`**, logon ID **`0x9d9f6d`** |

Those lines sit among 16,090 records of ordinary work, a forgotten phone that keeps locking an account,
and help desk activity. Finding them is the exercise.

## Speed

Total time from pressing Enter to a finished run: simulated, validated and exported.

| Preset | Company | Records | Time |
|---|---|---:|---:|
| `minimal` | 8 people, 3 days | 6,165 | **0.15 s** |
| `account-lockouts` | 10 people, 5 days | 12,204 | **0.24 s** |
| `password-spray` | 12 people, 7 days | 16,090 | **0.30 s** |
| `siem-json` | 15 people, 7 days | 22,640 | **0.39 s** |
| `low-visibility` | 40 people, 14 days | 83,035 | **0.87 s** |
| `handout-bundles` | 25 people, 7 days, plus 2 ZIPs | 29,316 | **1.38 s** |
| `max-size` | 60 people, 30 days | 265,682 | **4.75 s** |

In the benchmark harness, the simulation engine alone has processed **271,000 to 485,000 records per second**, and a
1,000-person, 30-day company (3.96 million records) stayed **under 500 MB of memory**.

<sub>Preset times: median of 3 runs with `--seed 42`, Native AOT build, Windows 11, Core i9-14900KF, 32 GB RAM. `max-size` ranged
from 2.6 to 5.7 s. A normal `dotnet build` starts more slowly. The CLI currently accepts up to 60 employees; larger sizes
run only in the benchmark harness. All measurements are in [`PROGRESS.md`](PROGRESS.md).</sub>

## Who it is for

| You are | Veyra gives you | Start with |
|---|---|---|
| **A student** | A real investigation on your own laptop, with hints when you are stuck and CSV files for a spreadsheet | `veyra quickstart` |
| **An instructor** | A learner ZIP and an instructor ZIP. A new seed gives a new company, names and addresses | `veyra generate --preset handout-bundles` |
| **A home-lab builder** | JSON logs to load into your own SIEM or scripts, with no machines to run | `veyra generate --preset siem-json` |
| **A detection engineer** | Labeled activity with ground truth, including harmless look-alikes that expose noisy rules | `veyra generate --preset low-visibility` |

## What it does today

- **Three investigations.** An RDP password spray that ends in a break-in, a stale phone password that looks like an attack,
  and an administrator whose routine commands look like an intruder's. Attack steps are mapped to MITRE ATT&CK.
- **Six log sources.** Windows Security, Sysmon, Terminal Services, the Windows System log, Zeek DNS and pfSense.
- **Seven export formats.** Windows event XML, ECS-aligned JSON, CSV, syslog, Zeek TSV, Zeek JSON, and Veyra's own JSON lines.
- **Three logging levels.** Default Windows, a recommended baseline, or a verbose lab. The same attack leaves different evidence.
- **Repeatable by design.** The same version, seed and options give byte-identical canonical output, checked in CI on Windows, Linux and macOS.
- **Checked output.** Every run is validated for matching sessions, process parents, timestamps and safety rules.
- **Made for scripts too.** Every result is available with `--output json`, and [presets](docs/USAGE.md) can be saved and reused.

## Get started

You need Git and the [.NET SDK 10.0.405](https://dotnet.microsoft.com/download/dotnet/10.0). In PowerShell:

```powershell
git clone https://github.com/vylera/Veyra.git
cd Veyra
git checkout feat/phase-1
dotnet build Veyra.slnx -c Release
.\scripts\install.ps1      # current user only, no administrator rights
```

Open a new terminal, then run `veyra quickstart`. To remove it later, run `.\scripts\uninstall.ps1`; your runs are kept.
On Linux and macOS, build the same way and run `dotnet run -c Release --project src/Veyra.Cli -- quickstart`.

```powershell
veyra preset list                                    # ready-made settings
veyra generate --preset password-spray --employees 20   # change any of them
veyra study --hints                                  # stuck? --answers shows the solution
veyra runs regenerate last                           # prove the run is repeatable
```

The [usage guide](docs/USAGE.md) covers everything else.

## Status

| Works today | Not yet |
|---|---|
| Command-line tool with quickstart, presets, study mode, export, bundles and validation | Desktop application, analysis workbench, replay and challenge modes |
| One small-business environment, 8 to 60 employees, 1 to 30 days | Larger and other environments; Linux, proxy, web and cloud logs |
| Automated tests on Windows, Linux and macOS | Expert review of how realistic the logs are |
| Memory use verified up to 1,000 employees | The end-to-end target of 150,000 records per second, to be tested on reference hardware |

[`PROGRESS.md`](PROGRESS.md) lists exactly what is and is not verified, and the [roadmap](docs/roadmap/roadmap.md) shows what comes next.

## Safety

Everything Veyra produces is synthetic. Veyra never implements malware, exploits, working
payloads, credential theft, or evasion. Malicious activity exists only as telemetry and
evidence of its effects. Addresses, domains, and other identifiers come from reserved
documentation ranges. Every output folder and bundle carries `SYNTHETIC-DATA-NOTICE.txt`.
See the [synthetic data policy](docs/specifications/synthetic-data-policy.md).

Do not execute generated scripts or open generated documents with macro-capable software.
Veyra itself never does.

## Why Veyra exists

Veyra started for two reasons: to build a practical cybersecurity tool the owner intends to use for learning and experimentation, and to get better at directing AI coding agents, including requirements definition, planning and prompt engineering. It is also an experiment in how far AI-assisted engineering can take a complex project under human direction.

## How Veyra is built

Veyra is developed with AI coding agents (Claude Code, and Google Antigravity for some work) under human direction.

- **AI agents** wrote nearly all of the implementation: code, tests, debugging, and most of the documentation.
- **The project owner** sets the goals, requirements and priorities, directs the agents, checks their results, and makes the project decisions.
- **Verification:** the repository has an automated test suite and continuous integration on Windows, Linux and macOS. The generated telemetry has **not** yet had an expert realism review; see `PROGRESS.md` for what has and has not been verified.

Commits made by agents carry a `Co-Authored-By` trailer. Please review the code as you would any other project's: passing tests do not prove correctness, and reports of anything that looks wrong are welcome.

## Documentation

Start with the [usage guide](docs/USAGE.md), or the [documentation index](docs/README.md) and
[architecture overview](docs/architecture/01-architecture-overview.md) if you want to work on Veyra.
The [acceptance criteria](docs/roadmap/acceptance-criteria.md) define when each phase is done.

## Building and testing

```powershell
dotnet build Veyra.slnx -c Release                  # warnings are errors
dotnet test --project tests/Veyra.Tests -c Release
./eng/scripts/aot-smoke.ps1 -Rid win-x64            # native executable, as measured above
```

The native build also needs a C++ toolchain: Visual Studio with *Desktop development with C++* on Windows,
`clang` and `zlib1g-dev` on Debian or Ubuntu, or the Xcode command line tools on macOS.

Veyra sends no telemetry. Parts of the .NET toolchain do unless you turn them off
([details](docs/architecture/07-dependency-evaluation.md#7-build-and-test-telemetry)):

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
```

```
├── src/          # engine (Core), content compiler, exporters, storage, CLI
├── content/      # the built-in pack: scenarios, sensors, names, templates
├── tests/        # test suite and fixtures
├── benchmarks/   # scale and speed measurements
├── scripts/      # Windows install and uninstall
├── eng/          # build, determinism and AOT checks
└── docs/         # guides, specifications, decisions, roadmap
```

## Contributing

- Ownership boundaries, required reviewers, and the contract change process are in
  [agent ownership](docs/architecture/10-agent-ownership.md).
- Decisions are recorded as [ADRs](docs/adr/README.md).
- Commits follow [Conventional Commits](https://www.conventionalcommits.org/) and stay small.
- New packages need an ADR and an entry in the
  [dependency evaluation](docs/architecture/07-dependency-evaluation.md).

## License

Veyra, including its built-in content, is available under the [MIT License](LICENSE). MITRE ATT&CK technique
names are © The MITRE Corporation. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) has MITRE's terms and the
licenses of the third-party packages.
