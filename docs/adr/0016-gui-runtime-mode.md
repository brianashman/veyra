# ADR-0016: GUI runtime mode

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [AOT report §7](../architecture/08-native-aot-compatibility.md#7-gui), [GUI §10](../architecture/06-gui-information-architecture.md#10-performance-budgets), [ADR-0015](0015-gui-framework-and-design-system.md) |

## Context

The brief allows the GUI to use JIT. Avalonia itself supports Native AOT when compiled bindings
are used. However, the GUI's component closure (Semi, Ursa, Dock, AvaloniaEdit with TextMate,
ScottPlot, DataGrid) has no consistent AOT declarations, so an AOT GUI would need its own
verification and possibly workarounds, for little user benefit in a desktop application.

## Decision

1. Veyra.Gui runs on **JIT**. It is published **self-contained** per runtime identifier
   (win-x64, linux-x64, osx-arm64), so users do not need a separately installed .NET runtime.
2. Published builds use **ReadyToRun** (`PublishReadyToRun=true`) to reduce startup time.
3. The GUI follows AOT-ready practices anyway: compiled bindings, a build-time view locator,
   source-generated MVVM and JSON, and AOT rules A-1 to A-8. A later switch to Native AOT remains
   possible.
4. Native AOT for the GUI is reconsidered no earlier than Phase 5, by a new ADR, after a spike.

## Alternatives considered

- **Native AOT for the GUI now.** Rejected: an unverified closure, a larger verification
  matrix, and no requirement for it.
- **Framework-dependent deployment.** Rejected for end users: installing the matching runtime is
  friction for learners. It remains available for developers.

## Consequences

- The GUI package is larger than an AOT binary would be. Startup must still meet ≤ 2.5 s to an
  interactive Home screen on the reference machine.
- Reflection-related bugs cannot hide in the GUI because the AOT-ready practices are enforced.

## Verification

- Startup measurement in the release checklist (GUI §10).
- The headless test suite runs against the same view models and views as the published app.
