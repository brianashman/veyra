# Veyra

Veyra generates realistic and entirely synthetic enterprise environments, telemetry, incidents,
forensic evidence, documents, and interactive investigation exercises. It is for people who
need hands-on practice in cybersecurity, IT operations, and software engineering but have no
access to a real enterprise.

> **Status: early development.** A command-line tool works today, with one small-business
> environment and three scenarios. There is no release yet, and the desktop application and
> workbench do not exist. See [`PROGRESS.md`](PROGRESS.md) for what is and is not verified.

## Try it

You need Git and the .NET SDK 10.0.405. In PowerShell, from the repository folder:

```powershell
dotnet build Veyra.slnx -c Release
Set-Alias veyra .\src\Veyra.Cli\bin\Release\net10.0\veyra.exe
veyra quickstart      # makes a small investigation
veyra study           # shows the briefing and questions
veyra preset list     # settings for students, classrooms, home labs and more
```

You do not need a server, a SIEM or a large network. The [usage guide](docs/USAGE.md) covers the rest.

## What Veyra will produce

- **Organizations that behave over time:** people, identities, hosts, networks, services,
  schedules, and administrative history, generated from environment blueprints such as a small
  business, a hospital, or a hybrid Active Directory enterprise.
- **Telemetry in native formats:** Windows Security, Sysmon, Zeek, pfSense, and later Linux,
  proxy, web server, and cloud audit logs. Every record comes from a simulated action, so one
  action produces consistent records across sources, with matching IDs, timestamps, process
  trees, and sessions.
- **Investigation scenarios:** narratives, ATT&CK mappings, detection opportunities, hints,
  separate answer keys, and benign look-alike situations that train judgment.
- **Matching forensic evidence, exports, replay, an analysis workbench, and challenge modes.**
- **Reproducible runs:** the same inputs produce byte-identical canonical output on Windows,
  Linux, and macOS.

Veyra ships as a Native AOT command-line tool and an Avalonia desktop application that share
one application layer.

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

Start with the [documentation index](docs/README.md) and the
[architecture overview](docs/architecture/01-architecture-overview.md). The
[roadmap](docs/roadmap/roadmap.md) describes the phases. The
[acceptance criteria](docs/roadmap/acceptance-criteria.md) define when each phase is done.

## Repository layout

```
├── docs/                    # architecture, specifications, ADRs, roadmap
├── eng/analyzers/           # banned-API lists for determinism and Core isolation
├── Directory.Build.props    # shared build policy (nullable, warnings as errors, analyzers, AOT)
├── Directory.Packages.props # central package versions, each with its evaluation note
├── global.json              # .NET SDK 10.0.405, Microsoft.Testing.Platform runner
└── .editorconfig  .gitattributes  .gitignore
```

Phase 0 adds `src/`, `tests/`, `benchmarks/`, `content/`, and `schemas/`
([solution structure](docs/architecture/02-solution-dependencies.md#4-repository-layout)).

## Prerequisites for implementation

- **.NET SDK 10.0.405** (.NET 10 LTS). `global.json` allows later 10.0 feature bands and no
  prerelease SDKs.
- **Native AOT toolchain** for publishing the CLI:
  - Windows: Visual Studio 2022 or later with the *Desktop development with C++* workload;
  - Linux: `clang` and the zlib development package (`zlib1g-dev` on Debian and Ubuntu);
  - macOS: the Xcode command line tools.
- Git.

## Toolchain telemetry

The Veyra product will send no telemetry. Parts of the toolchain do, unless they are turned off
([dependency evaluation §7](docs/architecture/07-dependency-evaluation.md#7-build-and-test-telemetry)).
Set these variables before building or testing:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
```

```sh
export DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
```

Phase 0 adds `eng/dev-env.ps1` and `eng/dev-env.sh`, which set them for you. Avalonia ignores
its opt-out on machines where every Avalonia licence ticket is Community or Trial.

## Building and testing

Not available yet. Phase 0 creates the solution. After that, `dotnet build` builds everything
with warnings as errors, and `dotnet test` runs the test suite on Microsoft.Testing.Platform.

## Contributing

- Ownership boundaries, required reviewers, and the contract change process are in
  [agent ownership](docs/architecture/10-agent-ownership.md).
- Decisions are recorded as [ADRs](docs/adr/README.md).
- Commits follow [Conventional Commits](https://www.conventionalcommits.org/) and stay small.
- New packages need an ADR and an entry in the
  [dependency evaluation](docs/architecture/07-dependency-evaluation.md).

## License

Not chosen yet. The repository owner decides the code and content licenses before Phase 1.
Third-party notices are generated from the restored dependency closure for every release.
