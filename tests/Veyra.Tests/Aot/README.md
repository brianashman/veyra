# Phase 0 Verification Gate Spikes (G0.2–G0.5)

Throwaway spike projects for gates G0.3 (Native AOT package spike) and G0.4 (Avalonia GUI stack spike) MUST live outside the product projects (`src/*`) and outside `Veyra.slnx` per roadmap §8 so GUI packages never enter `Veyra.Gui.csproj` during Phase 0.

- **G0.2**: `dotnet restore Veyra.slnx --locked-mode` + `dotnet list Veyra.slnx package --include-transitive` compared against `docs/architecture/07-dependency-evaluation.md` §6.
- **G0.3**: Throwaway console app referencing `System.CommandLine`, `Spectre.Console`, `Microsoft.Data.Sqlite` (FTS5 query), `Microsoft.Extensions.Logging`, `Microsoft.Extensions.DependencyInjection`, `Serilog`, `Serilog.Sinks.File`, `Serilog.Extensions.Logging`, `YamlDotNet` (parser only), `Sep`, and source-generated `System.Text.Json`, published with `-p:PublishAot=true -p:TrimmerSingleWarn=false` on native `win-x64`, `linux-x64`, `osx-arm64`.
- **G0.4**: Throwaway Avalonia 12 window using Semi theme, Ursa control, DataGrid, Dock layout, AvaloniaEdit with TextMate grammar, ScottPlot chart, and compiled bindings, built with TEL-1 variables.
- **G0.5**: `dotnet test --project tests/Veyra.Tests/Veyra.Tests.csproj` (xunit.v3 4.0.4 on MTP, AwesomeAssertions 9.6.0, in-house snapshot helper, Avalonia.Headless session) with TEL-1 variables.

Results are recorded in `docs/architecture/aot-evidence/`.
