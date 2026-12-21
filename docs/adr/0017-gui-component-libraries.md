# ADR-0017: GUI component libraries

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Dependency evaluation §3.7 and §4](../architecture/07-dependency-evaluation.md#37-gui), [GUI §5.5](../architecture/06-gui-information-architecture.md#55-workbench), [solution dependencies §3](../architecture/02-solution-dependencies.md#3-package-references-per-project) |

## Context

The workbench needs a virtualized data grid over millions of records, dockable panes with
saved layouts, a read-only code viewer with syntax highlighting for XML, JSON, and log formats,
and time-density charts. The rest of the GUI needs richer controls than Avalonia's defaults:
tag inputs, badges, timelines, and form layouts.

## Decision

| Need | Package | Version | License |
|---|---|---|---|
| Additional controls and Semi styling | Irihi.Ursa, Irihi.Ursa.Themes.Semi | 2.3.2 | MIT |
| Data grid | Avalonia.Controls.DataGrid, Semi.Avalonia.DataGrid | 12.1.2, 12.2.0 | MIT |
| Docking | Dock.Avalonia, Dock.Avalonia.Themes.Fluent, Dock.Model.Mvvm | 12.2.0 | MIT |
| Record viewer | Avalonia.AvaloniaEdit, AvaloniaEdit.TextMate | 12.0.0 | MIT |
| Charts | ScottPlot.Avalonia | 5.1.59 | MIT |

Rules:

1. Packages enter the GUI in the phase that needs them. Dock, AvaloniaEdit, and ScottPlot arrive
   with the workbench, not in Phase 0.
2. The data grid is bound to a paging collection over the workbench index (keyset pagination);
   it never holds a whole run in memory.
3. Developer diagnostics packages are not referenced by the product.

## Alternatives considered

| Package | Why not chosen |
|---|---|
| Avalonia.Controls.TreeDataGrid 12.3.4 | No license metadata; depends on `AvaloniaUI.Licensing` (commercial licensing) |
| LiveChartsCore.SkiaSharpView.Avalonia 2.2.0 | Depends on Avalonia 11.0.0 |
| SukiUI 7.0.1 | Depends on `System.Linq.Dynamic.Core`; no license metadata |
| Avalonia.Diagnostics | No 12.x release |

## Consequences

- SkiaSharp resolves to 3.119.4 (required by Avalonia.Skia 12.2.2, compatible with ScottPlot).
  SkiaSharp 4.x must not be pinned until Avalonia supports it.
- The Windows closure includes the ANGLE natives (BSD-3-Clause), which need attribution.
- Five component families must be kept in step with Avalonia releases. Dock and Semi follow
  Avalonia's version numbers, which makes compatibility visible.

## Verification

- G0.4 GUI spike with every component on Windows, Linux, and macOS.
- G0.2 transitive listing and license review.
