# Native AOT Compatibility Report

| | |
|---|---|
| Status | Proposed. **No AOT build has been run yet** (build tooling requires approval) |
| Deliverable | 11. Native AOT compatibility report |
| Owner | AG-01 Platform & Build. Each library's agent owns its code's compliance |
| Related | [Dependency evaluation](07-dependency-evaluation.md), [ADR-0008](../adr/0008-cli-command-parsing.md), [ADR-0010](../adr/0010-json-source-generation.md), [ADR-0016](../adr/0016-gui-runtime-mode.md) |

---

## 1. Scope

| Project | Native AOT | How it is enforced |
|---|---|---|
| Veyra.Cli | **Published with `PublishAot=true`** | `Directory.Build.props` (Native AOT command-line host group) |
| Veyra.Core, Veyra.Content, Veyra.Application, Veyra.Infrastructure, Veyra.Exporters, Veyra.Replay | **Must be AOT-compatible** (they are in the CLI closure) | `IsAotCompatible=true`, which enables the trim, AOT, and single-file analyzers. Their warnings are errors |
| Veyra.Gui | JIT with ReadyToRun ([ADR-0016](../adr/0016-gui-runtime-mode.md)) | Not gated. AOT-ready practices are required (§3) so a later switch stays possible |
| Veyra.Tests, Veyra.Benchmarks | JIT | Not gated. One test job runs the AOT smoke suite against the published CLI (§5) |

The status vocabulary in this report:

| Status | Meaning |
|---|---|
| **Verified** | A recorded Veyra build log (§6) shows a clean AOT publish and passing smoke tests |
| **Declared** | The package's own project file declares `IsAotCompatible` or `IsTrimmable`. A claim, not proof |
| **Unverified** | No declaration, or the declaration was not checked |
| **Incompatible** | The package declares itself incompatible, or a build shows warnings that cannot be fixed |

Today **nothing is Verified**. Every row in §4 becomes Verified only through gate G0.3.

## 2. Build configuration

Already in [`Directory.Build.props`](../../Directory.Build.props):

| Setting | Where | Purpose |
|---|---|---|
| `IsAotCompatible=true` | All six CLI-closure libraries | Turns on `EnableTrimAnalyzer`, `EnableAotAnalyzer`, `EnableSingleFileAnalyzer`, and `IsTrimmable` |
| `TreatWarningsAsErrors=true` | All projects | IL2xxx (trim) and IL3xxx (AOT and single-file) warnings fail the build |
| `PublishAot=true` | Veyra.Cli | Native AOT publish |
| `TrimmerSingleWarn=false` | Veyra.Cli | Reports each warning inside packages individually instead of one summary warning per assembly |
| `InvariantGlobalization=true` | Veyra.Cli | No ICU dependency. All formatting is culture-invariant by design (§3) |
| `OptimizationPreference=Speed` | Veyra.Cli | Favors throughput over size |
| `JsonSerializerIsReflectionEnabledByDefault=false` | Veyra.Cli, Veyra.Gui | Reflection-based `System.Text.Json` fails in every build, not only in published ones ([ADR-0010](../adr/0010-json-source-generation.md)) |

## 3. Coding rules for AOT-compatible projects

These rules apply to the six CLI-closure libraries and the CLI. The GUI follows rules A-1 to A-8
as well, so it never accumulates reflection debt.

| Rule | Requirement | Enforced by |
|---|---|---|
| A-1 | JSON uses `System.Text.Json` source generation only: one `JsonSerializerContext` per assembly, and every serialized type is listed. No `JsonSerializer` overloads without `JsonTypeInfo` | AOT analyzer (IL2026/IL3050), reflection switch off (§2) |
| A-2 | No `Activator.CreateInstance(Type)`, `Type.GetType(string)`, `Assembly.Load*`, `MakeGenericType`/`MakeGenericMethod` on runtime types, `System.Reflection.Emit`, `Expression.Compile`, or `dynamic` | Trim and AOT analyzers (IL2026, IL2070, IL3050 and related). Veyra.Core's isolation list also bans the most common of these APIs outright |
| A-3 | Registries (actions, observations, sensors, export formats, content kinds, CLI commands) are explicit: static tables written by hand or generated at build time. Never assembly scanning or attribute discovery at run time | Architecture tests ([testing §4.1](09-testing-and-validation.md#41-architecture-tests)) |
| A-4 | Dependency injection uses explicit registrations with concrete types or factory lambdas. No open-generic registrations and no `ActivatorUtilities` on runtime types | Code review checklist, AOT analyzer |
| A-5 | Regular expressions use `[GeneratedRegex]`. `RegexOptions.Compiled` is banned: Native AOT cannot generate code at run time and silently falls back to the interpreter, so JIT and AOT builds would perform differently | Banned-symbol entry `F:System.Text.RegularExpressions.RegexOptions.Compiled` (Phase 0 addition) |
| A-6 | Logging uses `[LoggerMessage]` source-generated methods | CA1848 at error severity (`.editorconfig`) |
| A-7 | No `Microsoft.Extensions.Configuration` binding. Settings are JSON files read through A-1 | Package policy (the package is not referenced) |
| A-8 | YAML uses YamlDotNet's parser and event stream only. `Deserializer` and `Serializer` are banned | A Veyra.Content banned-symbol file (Phase 0 addition) |
| A-9 | Built-in content packs are embedded resources read with `GetManifestResourceStream`. No assembly-location paths (`Assembly.Location` is empty in single-file and AOT apps) | Single-file analyzer (IL3000) |
| A-10 | Locale-dependent output (for example localized date formats in synthetic documents) comes from content-defined format tables, never from ICU or `CultureInfo` data, which differ between operating systems | Determinism banned-symbol list, determinism tests |
| A-11 | Generated output uses Veyra's embedded time-zone rules. `TimeZoneInfo` is banned in the deterministic projects. Hosts may use `TimeZoneInfo.Local` only to display wall-clock metadata, such as when a run was created | Determinism banned-symbol list ([ADR-0007](../adr/0007-embedded-time-zone-rules.md)) |
| A-12 | Suppressing an IL2xxx or IL3xxx warning in Veyra code requires `UnconditionalSuppressMessage` with a justification, a test that exercises the suppressed path in the AOT smoke suite, and reviewer approval from AG-01. Warnings inside packages are never suppressed: the package is fixed upstream or replaced | Review checklist |

## 4. Package status

| Package | In CLI closure | Declared upstream | Specific risk | Fallback | Gate |
|---|---|---|---|---|---|
| System.CommandLine 2.0.16 | Yes | Declared | Low: no reflection binding in 2.0 | ConsoleAppFramework 5.8.1 | G0.3 |
| Spectre.Console 0.57.2 | Yes | Declared (net8.0+) | Medium: new `Spectre.Console.Ansi` dependency **unverified**; some widgets may use reflection internally | Plain renderers (already required for redirected output) | G0.3 exercises every widget in [CLI §8](05-cli-command-structure.md#8-implementation-structure) |
| Microsoft.Data.Sqlite 10.0.16 (+ SQLitePCLRaw 2.1.14) | Yes | `.Core` declared | Medium: native library loading in AOT; **FTS5 availability in the bundled e_sqlite3 is unverified**; whether the native library can be linked statically is unverified | Ship `e_sqlite3` beside the executable (expected default). Without FTS5: token tables with B-tree indexes in the workbench index (slower search, same results) | G0.3 runs an FTS5 query in the published binary on each runtime identifier |
| Microsoft.Extensions.DependencyInjection 10.0.16 | Yes | Runtime library, annotated | Low with rule A-4 | — | G0.3 |
| Microsoft.Extensions.Logging 10.0.16 | Yes | Runtime library, annotated | Low with rule A-6 | — | G0.3 |
| Serilog 4.4.2 | Yes | Declared (net7.0+) | Low | In-house rolling-file `ILoggerProvider` | G0.3 |
| Serilog.Sinks.File 8.0.0 | Yes | **Unverified** | Medium | In-house rolling-file `ILoggerProvider` | G0.3 |
| Serilog.Extensions.Logging 10.0.0 | Yes | **Unverified** | Medium | In-house rolling-file `ILoggerProvider` | G0.3 |
| YamlDotNet 18.1.2 (parser only) | Yes | **Unverified** | Medium: the package also contains reflection-based serialization, which Veyra never calls; the trimmer should remove it, but warnings may still surface | VYaml 1.6.2 parser; second fallback: an in-house parser for Veyra's restricted YAML profile | G0.3 parses every built-in content file in the published binary |
| Sep 0.19.0 | Yes | Declared | Low | Handwritten CSV writer (Veyra writes far more CSV than it reads) | G0.3 |
| System.Text.Json (in the runtime) | Yes | Runtime library | Low with rule A-1 | — | G0.3 |
| Avalonia 12.2.2 and GUI packages | No (GUI is JIT) | Not required | — | — | G0.4 (functional only) |

## 5. Verification

**Gate G0.3, the AOT spike** (Phase 0, after approval to run build tooling): a throwaway console
application that references every CLI-closure package and exercises the code paths Veyra uses:
command parsing with subcommands and completion, each Spectre.Console widget, a SQLite database with
an FTS5 table and query, logging through Serilog to a rolling file, DI resolution of a small
graph, YAML parsing of a representative content file, CSV writing with Sep, and JSON round trips
through a source-generated context. It is published with `PublishAot` on **win-x64, linux-x64, and
osx-arm64**, each on a native runner (Native AOT does not cross-compile between operating systems).

Pass conditions:

1. zero IL2xxx and IL3xxx warnings with `TrimmerSingleWarn=false`;
2. the smoke program passes on each runtime identifier;
3. binary size and cold-start time are recorded as a baseline. Phase 0 sets no limit. The product
   target of at most 60 ms cold start ([architecture §9.8](01-architecture-overview.md#98-performance-and-memory-targets))
   becomes a gate at the end of Phase 1 ([acceptance criteria P1-8](../roadmap/acceptance-criteria.md#42-phase-1-minimal-realistic-product)).

**Continuous checks after Phase 0:**

| Check | When | Pass condition |
|---|---|---|
| Analyzer build of CLI-closure libraries | Every pull request | No IL2xxx or IL3xxx diagnostics |
| AOT publish of Veyra.Cli on the three runtime identifiers | Every pull request touching a CLI-closure project or `Directory.*.props`; nightly otherwise | Publish succeeds with zero warnings |
| AOT smoke suite on the published binary | Same as above | `veyra version`, `veyra doctor --output json`, `veyra content validate`, and a small `veyra generate` with a fixed seed all succeed |
| AOT/JIT parity | Nightly | The canonical-dataset digests from the AOT binary equal those from the JIT build of the same commit, for the parity fixture set ([testing §6](09-testing-and-validation.md#6-determinism-verification)) |
| Size and startup tracking | Nightly | A regression above 10% against the last release baseline opens an issue |

## 6. Evidence records

Each gate run is recorded in `docs/architecture/aot-evidence/<yyyy-mm-dd>-<rid>.md` with:

- commit, SDK version (`dotnet --version`), runtime identifier, and runner image;
- the exact publish command;
- the warning count (with the full warning list if nonzero);
- binary size and the size of shipped native libraries;
- cold-start time of `veyra version` (median of 20 runs);
- smoke-suite results and parity digests.

When a record shows a package passing, its row in §4 changes from *Declared* or *Unverified* to
*Verified*, with a link to the record.

## 7. GUI

The GUI runs on JIT with ReadyToRun ([ADR-0016](../adr/0016-gui-runtime-mode.md)) because AOT is
not required for a desktop application and the GUI's component closure (themes, docking, editor,
charts) has no consistent AOT declarations. The GUI still follows the practices that keep AOT
possible later: compiled bindings by default (`AvaloniaUseCompiledBindingsByDefault`), a
build-time view locator instead of name-based reflection, source-generated MVVM, and rules A-1 to
A-8. A GUI AOT spike is optional and not before Phase 5.

## 8. Open items

| ID | Item | Resolution |
|---|---|---|
| AOT-OI-1 | FTS5 availability in SQLitePCLRaw 2.1.14's e_sqlite3 on all three runtime identifiers | G0.3 |
| AOT-OI-2 | YamlDotNet parser under the trimmer | G0.3 |
| AOT-OI-3 | Spectre.Console.Ansi declaration and widget behavior | G0.3 |
| AOT-OI-4 | Serilog satellites | G0.3 |
| AOT-OI-5 | Static linking of e_sqlite3 into the CLI executable (nice to have) | G0.3 investigation |
| AOT-OI-6 | Whether linux-arm64 and osx-x64 are release targets | Owner decision before Phase 1 release |
