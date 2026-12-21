# Phase 1 progress (branch `feat/phase-1`, from `feat/phase-0` 21473af)

Read this first when resuming. Source of truth for requirements: `docs/roadmap/acceptance-criteria.md` §4.2.

## Status: Phase 1 is NOT complete. Only the first engine building block exists.

### Done and verified (Release build 0 warnings; 164/164 tests pass locally on win-x64)
- M01 foundation: `Veyra.Core.Simulation.ScheduleKey`, `Scheduler<TItem>` (design §2.2: time, then global
  sequence; rejects scheduling into the past) and `SinkBuffer<TRecord>` (design §8: min-heap by
  `(WriteTime, EmitSequence)`, watermark flush, consecutive `SinkSequence`, `RecordId` composition,
  initial sequence offset for warm-up). Tests: `tests/Veyra.Tests/Veyra.Core/Simulation/`.

### Not started (everything else in Phase 1)
- M01: engine loop and warm-up phases, `ActionRegistry`/handlers/`ActionContext`, `CausalContext`,
  observations, sensors, host clocks with skew, behaviors (employee/admin/automation), noise.
- M02/M03: world generator, scenario DSL compiler, expectations/detections/question sets/answer keys.
- Content: `veyra.core` Phase 1 datasets and catalogs (no `content/` folder exists yet).
- Six sources: windows.security, windows.sysmon, windows.terminalservices, windows.system, dns.zeek, firewall.pfsense.
- M05: `vcd/1`, seven export formats, three profiles, bundles. Validation stage. M06 CLI (Program.cs is a stub).
- M11 SQLite run catalog. User guide.

### Acceptance criteria (P1-1..P1-10): none met yet. Human-only: QA-1 expert review. CI-only: 3-OS determinism matrix.

### Notes
- Public API: after adding public types, append the RS0016 symbols to `PublicAPI.Unshipped.txt`.
- Naming rule IDE1006: private static fields need `_` prefix; IDE0008 forbids `var`.

### Next task
`ActionContext`/`ActionRegistry`/`CausalContext` and the engine loop (design §2.1, §6.1, §6.2), then one
vertical slice (a logon action -> windows.security 4624 sensor) before widening.
