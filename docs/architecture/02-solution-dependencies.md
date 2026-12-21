# Solution Structure and Dependency Rules

| | |
|---|---|
| Status | Proposed |
| Deliverable | 2. Solution dependency diagram |
| Decisions | [ADR-0003](../adr/0003-solution-structure.md), [ADR-0004](../adr/0004-core-isolation.md) |

## 1. Project dependency diagram

Solid arrows are `ProjectReference`s. Dotted arrows are test-only or benchmark-only
references. No other project reference is permitted.

```mermaid
flowchart TB
    subgraph hosts[Hosts]
        CLI["Veyra.Cli<br/><i>Exe · Native AOT</i>"]
        GUI["Veyra.Gui<br/><i>WinExe · Avalonia · JIT</i>"]
    end
    APP["Veyra.Application<br/><i>use cases · jobs · ports</i>"]
    INF["Veyra.Infrastructure<br/><i>SQLite · file system · logging · composition</i>"]
    REP["Veyra.Replay<br/><i>pacing · rebasing · targets</i>"]
    CON["Veyra.Content<br/><i>packs · YAML profile · compiler</i>"]
    EXP["Veyra.Exporters<br/><i>formats · canonical dataset</i>"]
    CORE["Veyra.Core<br/><i>domain · simulation · telemetry<br/>ZERO third-party dependencies</i>"]
    TST["Veyra.Tests"]
    BEN["Veyra.Benchmarks"]

    CLI --> APP
    CLI --> INF
    GUI --> APP
    GUI --> INF
    INF --> APP
    INF --> CON
    INF --> EXP
    INF --> REP
    INF --> CORE
    APP --> CON
    APP --> EXP
    APP --> REP
    APP --> CORE
    REP --> EXP
    REP --> CORE
    CON --> CORE
    EXP --> CORE

    TST -.-> CLI & GUI & INF & APP & REP & CON & EXP & CORE
    BEN -.-> INF & APP & CON & EXP & CORE
```

## 2. Allowed project references

✔ = allowed and expected, · = forbidden. Transitive references do not grant permission.
A project may only use **types** from the projects it references directly.

| From \ To | Core | Content | Exporters | Replay | Application | Infrastructure | Cli | Gui |
|---|---|---|---|---|---|---|---|---|
| **Core** | – | · | · | · | · | · | · | · |
| **Content** | ✔ | – | · | · | · | · | · | · |
| **Exporters** | ✔ | · | – | · | · | · | · | · |
| **Replay** | ✔ | · | ✔ | – | · | · | · | · |
| **Application** | ✔ | ✔ | ✔ | ✔ | – | · | · | · |
| **Infrastructure** | ✔ | ✔ | ✔ | ✔ | ✔ | – | · | · |
| **Cli** | · | · | · | · | ✔ | ✔ | – | · |
| **Gui** | · | · | · | · | ✔ | ✔ | · | – |

Hosts reference only Application and Infrastructure. Hosts **MAY** use Core value types
(`SimInstant`, IDs, `Diagnostic`) that appear in Application's public result types, because
those types are part of Application's public contract. They **MUST NOT** call Core
services directly.

## 3. Package references per project

Versions live only in [Directory.Packages.props](../../Directory.Packages.props). The
[dependency evaluation](07-dependency-evaluation.md) gives the evidence for each choice.

| Project | Runtime packages | Build-time analyzers |
|---|---|---|
| Veyra.Core | **none** | BannedApiAnalyzers (determinism and isolation lists), PublicApiAnalyzers |
| Veyra.Content | YamlDotNet, Sep | BannedApiAnalyzers (determinism list), PublicApiAnalyzers |
| Veyra.Exporters | Sep | BannedApiAnalyzers (determinism list), PublicApiAnalyzers |
| Veyra.Replay | none | PublicApiAnalyzers |
| Veyra.Application | Microsoft.Extensions.Logging.Abstractions, Microsoft.Extensions.DependencyInjection.Abstractions | PublicApiAnalyzers |
| Veyra.Infrastructure | Microsoft.Data.Sqlite, Microsoft.Extensions.Logging, Microsoft.Extensions.DependencyInjection, Serilog, Serilog.Sinks.File, Serilog.Extensions.Logging | PublicApiAnalyzers |
| Veyra.Cli | System.CommandLine, Spectre.Console | – |
| Veyra.Gui | Avalonia, Avalonia.Desktop, Avalonia.Fonts.Inter, Avalonia.Controls.DataGrid, Semi.Avalonia, Semi.Avalonia.DataGrid, Irihi.Ursa, Irihi.Ursa.Themes.Semi, CommunityToolkit.Mvvm, Dock.Avalonia, Dock.Avalonia.Themes.Fluent, Dock.Model.Mvvm, Avalonia.AvaloniaEdit, AvaloniaEdit.TextMate, ScottPlot.Avalonia | – |
| Veyra.Tests | xunit.v3, AwesomeAssertions, Avalonia.Headless, NodaTime (oracle only). Snapshot helper is in-house (owner decision OD-DEP-1) | – |
| Veyra.Benchmarks | BenchmarkDotNet | – |

The GUI packages are introduced in the phases that need them ([roadmap](../roadmap/roadmap.md)).
Dock, AvaloniaEdit, and ScottPlot come in with the workbench (Phase 2/3), not in Phase 0.

## 4. Repository layout

```
veyra/
├── Veyra.slnx                         # XML solution format (default in the .NET 10 SDK)
├── global.json                        # SDK 10.0.405, MTP test runner
├── Directory.Build.props              # shared build policy (roles, analyzers, AOT)
├── Directory.Packages.props           # central package versions
├── .editorconfig  .gitattributes  .gitignore
├── eng/
│   ├── analyzers/BannedSymbols.*.txt  # determinism and Core-isolation guards
│   └── scripts/                       # Phase 0: aot-smoke, determinism-matrix, schema-sync
├── src/
│   ├── Veyra.Core/
│   ├── Veyra.Content/
│   ├── Veyra.Exporters/
│   ├── Veyra.Replay/
│   ├── Veyra.Application/
│   ├── Veyra.Infrastructure/
│   ├── Veyra.Cli/
│   └── Veyra.Gui/
├── content/
│   └── packs/veyra.core/              # built-in pack sources, embedded into Veyra.Content
├── schemas/                           # generated JSON Schemas for authoring (checked in, CI-verified)
├── tests/Veyra.Tests/
├── benchmarks/Veyra.Benchmarks/
└── docs/
```

## 5. Project file conventions

Projects are created in Phase 0. Each `.csproj` stays minimal because policy lives in
`Directory.Build.props`.

| Project | `OutputType` | Notes |
|---|---|---|
| Veyra.Core | Library | `InternalsVisibleTo` Veyra.Tests and Veyra.Benchmarks only |
| Veyra.Content | Library | `EmbeddedResource Include="../../content/packs/veyra.core/**"` with `LogicalName` = pack-relative path. Packs are embedded byte-for-byte |
| Veyra.Exporters | Library | – |
| Veyra.Replay | Library | – |
| Veyra.Application | Library | – |
| Veyra.Infrastructure | Library | Owns `VeyraServiceCollectionExtensions.AddVeyra(...)`, the single composition helper |
| Veyra.Cli | Exe | `PublishAot`, `InvariantGlobalization`, `AssemblyName=veyra` (set by role in props) |
| Veyra.Gui | WinExe | `AvaloniaUseCompiledBindingsByDefault=true` (set by role in props) |
| Veyra.Tests | Exe | Required by xunit.v3 on Microsoft.Testing.Platform |
| Veyra.Benchmarks | Exe | Release configuration only for measurements |

Every library project includes `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. A
change to either file in a pull request is a **contract change**, governed by the process in
[agent ownership §5](10-agent-ownership.md#5-contract-change-process).

## 6. Layering inside Veyra.Core

Core is large, so its namespaces are layered as well. A namespace may depend only on
namespaces at the **same or a lower** level. Architecture tests enforce this (§7).

| Level | Namespaces | Purpose |
|---|---|---|
| 0 | `Veyra.Core.Primitives`, `.Time`, `.Randomness`, `.Text`, `.Validation` | IDs, simulation time, deterministic RNG and math, templating, diagnostics |
| 1 | `.World`, `.Definitions` | World entities and snapshot, compiled content definitions |
| 2 | `.Environment`, `.Observations`, `.Correlation` | World generation, observation payloads, correlation keys and provenance |
| 3 | `.Simulation` | Engine, scheduler, action framework, causal context, runtime host state |
| 4 | `.Platforms.Network` | Routing, NAT, DNS resolution, flows (shared by every platform) |
| 5 | `.Platforms.Windows`, `.Platforms.Linux`, `.Platforms.Cloud`, `.Platforms.Mail`, `.Platforms.Web`, `.Telemetry` (framework), `.Evidence` (framework) | Action handlers that model real systems. Sensor and evidence frameworks |
| 6 | `.Behaviors`, `.Telemetry.*` (sensors and records per source family), `.Evidence.*` | Actor behaviors, concrete sensors and evidence stores |
| 7 | `.Scenarios` | Scenario compilation and execution, expectations, answer keys |

Additional rules:

- `Platforms.X` **MUST NOT** depend on `Platforms.Y` for sibling platforms at level 5.
  Cross-platform interactions go through `Platforms.Network` or through scheduling an
  action request of the other platform.
- Sensors (`Telemetry.*`) **MUST NOT** depend on `Platforms.*`. Sensors render
  observations. They never invoke behavior.
- Nothing below level 7 may depend on `Scenarios`. Scenario-specific behavior is expressed
  only through action requests and causal labels.

## 7. Enforcement

| Mechanism | What it enforces | Where |
|---|---|---|
| Project references | §2 matrix | `ArchitectureTests.ProjectReferences` reads `src/**/*.csproj` and compares against the matrix |
| Assembly references (IL) | Core references only framework assemblies (`System.*`, `netstandard`). Content and Exporters reference only Core plus their listed packages | `ArchitectureTests.AssemblyReferences` uses `System.Reflection.Metadata`. No third-party architecture-test library ([dependency evaluation](07-dependency-evaluation.md#rejected-netarchtestrules)) |
| Namespace layering | §6 levels and rules | `ArchitectureTests.CoreLayering` scans type references between namespaces in the Veyra.Core assembly |
| Banned APIs | Determinism (wall clock, `System.Random`, OS time zones, culture, `System.Math` transcendental functions, file IO) and Core isolation (network, console, threads, reflection activation) | BannedApiAnalyzers with `eng/analyzers/BannedSymbols.*.txt`, compile-time error RS0030 |
| IL scan for banned members | Defense in depth for the same lists, including calls that analyzers miss | `ArchitectureTests.BannedMembers` |
| Public API | Every public surface change is visible in review | PublicApiAnalyzers RS0016/RS0017 as errors |
| AOT/trim analyzers | No reflection or dynamic code in the CLI closure | `IsAotCompatible=true` on AOT libraries, warnings as errors |
