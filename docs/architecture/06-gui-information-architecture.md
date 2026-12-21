# GUI Information Architecture

| | |
|---|---|
| Status | Proposed |
| Deliverable | 9. GUI information architecture |
| Owners | AG-15 GUI shell and design system, AG-16 Workbench and Learn features |
| Decisions | [ADR-0015](../adr/0015-gui-framework-and-design-system.md), [ADR-0016](../adr/0016-gui-runtime-mode.md), [ADR-0017](../adr/0017-gui-component-libraries.md) |
| Modules | [M07](../specifications/module-specifications.md#m07-desktop-gui), [M08](../specifications/module-specifications.md#m08-analysis-workbench), [M09](../specifications/module-specifications.md#m09-study-and-challenge-modules), [M10](../specifications/module-specifications.md#m10-event-replay), [M11](../specifications/module-specifications.md#m11-run-history-and-comparison) |

---

## 1. Principles

1. **Investigation first.** The product's center is the workbench, where people read
   records. Everything else (generation, history, content) exists to get them there.
2. **Calm density.** Analysts need dense tables. Learners need guidance. One layout serves
   both: dense content areas, generous chrome, and progressive disclosure of advanced
   options.
3. **No spoilers by accident.** Answers, labels, and provenance are hidden unless the user
   explicitly switches to instructor mode.
4. **Never block, never lose work.** Long operations run as jobs with visible progress and
   cancellation. Layouts, queries, bookmarks, and answers persist.
5. **Native fidelity on screen.** Records are always viewable exactly as the source wrote them,
   next to a parsed view.
6. **Accessible by construction** (§9).

## 2. Users and modes

| User | Goal | Typical path |
|---|---|---|
| Learner | Investigate a scenario, answer questions | Home → Learn → challenge → Workbench |
| Self-directed practitioner | Generate realistic data to practice tools | Generate → Runs → Export or Replay |
| Instructor | Prepare exercises, review answers, compare variants | Generate → Runs → Compare → bundles; instructor mode in Workbench |
| Content author | Validate and preview content | Content → validation → test generation |

**Learner mode** (default) and **instructor mode** are switched in the top bar. Instructor mode
shows labels, provenance chains, ground-truth timelines, bindings, and answer keys. An
optional local PIN deters casual switching. The UI states that this is a deterrent, not
security ([scenario DSL §11](../specifications/scenario-dsl.md#11-learner-and-instructor-separation)).

## 3. Application shell

```
┌──────────────────────────────────────────────────────────────────────────────────────┐
│ ◧ Veyra   [ Run: Spray drill, week 1 ▾ ]        [ Ctrl+K  Search or run a command ]  │
│                                                   ◔ 2 jobs   ◐ Learner ▾   ⚙          │
├──────┬───────────────────────────────────────────────────────────────────────────────┤
│ ⌂    │                                                                               │
│ Home │                                                                               │
│ ✚    │                         Content area (per route)                              │
│ Gen  │                                                                               │
│ ☰    │                                                                               │
│ Runs │                                                                               │
│ ⌕    │                                                                               │
│ Work │                                                                               │
│ ◎    │                                                                               │
│ Learn│                                                                               │
│ ⇉    │                                                                               │
│Replay│                                                                               │
│ ▤    │                                                                               │
│Cont. │                                                                               │
├──────┴───────────────────────────────────────────────────────────────────────────────┤
│ Data: %LOCALAPPDATA%\Veyra · veyra.core 0.1.0 · Synthetic data notice                │
└──────────────────────────────────────────────────────────────────────────────────────┘
```

- **Navigation rail** with icons **and** labels (collapsible to icons with tooltips).
- **Run context switcher**: Workbench, Learn, Replay, and Export act on the selected run.
- **Command palette** (Ctrl+K): navigation, recent runs, commands (generate, export, compare),
  and record-ID lookup.
- **Job center**: running and recent jobs with progress, cancel, and links to results.
- **Mode switch**: learner or instructor.

## 4. Navigation map

```mermaid
flowchart LR
    home[Home] --> gen[Generate wizard]
    home --> runs[Runs]
    home --> learn[Learn]
    gen --> progress[Generation progress] --> done[Run completed]
    done --> wb[Workbench]
    done --> learn
    runs --> detail[Run detail]
    detail --> wb
    detail --> cmp[Compare]
    detail --> exp[Export and bundles dialog]
    detail --> rep[Replay]
    learn --> chal[Challenge] --> wb
    chal --> res[Results]
    content[Content] --> pack[Pack detail] --> item[Item detail]
    settings[Settings]
```

| Route | Screen | Owner |
|---|---|---|
| `home` | Home | AG-15 |
| `generate` | Generate wizard, progress, completion | AG-15 |
| `runs`, `runs/{id}` | Run list, run detail | AG-15 |
| `compare/{a}/{b}` | Compare | AG-15 |
| `workbench/{run}` | Workbench | AG-16 |
| `learn`, `learn/{run}/{challenge}`, `learn/.../results` | Learn catalog, challenge, results | AG-16 |
| `replay/{run}` | Replay setup and monitor | AG-15 (view), AG-17 (service) |
| `content`, `content/{pack}`, `content/{pack}/{item}` | Content browser | AG-15 |
| `settings` | Settings and About | AG-15 |

Routes are internal identifiers for deep links between screens and for restoring state
on restart. They are not URLs exposed to the operating system.

## 5. Screens

### 5.1 Home

Recent runs (cards with status and validation badges), **quick starts** ("Investigate a
password spray: 15 minutes, difficulty 2"), continue-learning list, and content highlights.
Empty state on first launch: the synthetic-data notice, a one-click "Generate your first
environment" with the Phase 1 defaults, and a short explanation of what Veyra creates.

### 5.2 Generate wizard

| Step | Content | Key controls |
|---|---|---|
| 1 Environment | Blueprint cards: industry, size, identity model, and distinguishing features. Parameters: size slider, locale, headquarters time zone | Card grid, parameter form with validation messages inline |
| 2 Scenarios | Compatible scenarios with family, difficulty, estimated time, techniques. Benign twins suggested. Parameters per scenario | Filter chips, compatibility badges with reasons when incompatible |
| 3 Visibility | Sensor posture as a **matrix** of host roles × sources, with gaps highlighted and their teaching effect explained ("No process creation events on workstations") | Posture selector, per-cell explanations |
| 4 Time | Window start and length, warm-up, evidence acquisition time, noise level | Date picker in the organization's time zone, with DST notes |
| 5 Outputs | Export profiles and formats, evidence collection, bundles, workbench index | Checkboxes grouped by audience (learner, SIEM lab, instructor) |
| Review | Summary, estimates (records, disk size, duration), seed (advanced), validation of the plan | Generate button. "Save as spec" |

**Progress view**: pipeline stages with state icons and labels, a live simulated clock, counts
per source, throughput, and cancel. No indeterminate spinners longer than 2 s without text.
**Completion view**: validation summary with errors and warnings expandable to diagnostics,
then primary actions **Open in Workbench**, **Start challenge**, **Export**.

### 5.3 Runs

The list is a virtualized table: name, blueprint, scenarios, window, created, status, size,
validation, and tags. Filters and search are at the top, and a column chooser is available.

The run detail page has tabs:

- **Overview**: spec summary and seed.
- **World**: people, hosts, and network summary. The full world view is instructor-only.
- **Sources**: volume per source and host, as a chart and a table.
- **Validation**: diagnostics, pivot quality, and "not observable" expectations.
- **Outputs**: files with digests and a reveal-in-folder button.
- **Notes and tags**.

Actions: Export, Bundle, Replay, Compare with…, Regenerate, Verify, and Delete (confirmation
dialog that names the run and its size).

### 5.4 Compare

Two run pickers. Sections: specification diff (side by side), content lock diff, volume
diff per source (bar chart and table), expectation and detection results, validation diff,
and alignment statistics. "Export comparison" writes Markdown or JSON.

### 5.5 Workbench

```
┌────────────────────────────────────────────────────────────────────────────────────┐
│ [ source:windows.security event:4625 LogonType:3                ]  ⏱ Mar 2–9 ▾  ▶ │
├───────────────────────────────┬────────────────────────────────────────────────────┤
│ Timeline (density by source)  │ Record inspector                                   │
│ ▁▂▁▁▃█▇▂▁▁▁▂▁▁▁▃▁ …           │ [ Native ] [ Fields ] [ Keys ] [ Provenance* ]     │
├───────────────────────────────┤ <Event xmlns="…">                                  │
│ Results (virtualized)         │   <System> … <EventID>4625</EventID> …             │
│ Time (UTC)       Host   Event │   <Data Name="IpAddress">198.51.100.23</Data>      │
│ 03-03 01:42:07   RDS-01 4625  │ Keys:  IpAddress 198.51.100.23  → pivot (37)       │
│ 03-03 01:42:09   RDS-01 4625  │        TargetUserName j.ortiz  → pivot (5)         │
│ …                             │                                                    │
├───────────────────────────────┴───────────────┬────────────────────────────────────┤
│ Detections  ✔ d-spray-volume (1 hit) …        │ Bookmarks & notes                  │
└───────────────────────────────────────────────┴────────────────────────────────────┘
* instructor mode only
```

- Panes are dockable (Dock.Avalonia). Layouts are saved per user, with a "Reset layout"
  command.
- **Results grid**: virtualized paging over the SQLite index. Column sets are chosen per
  source. Times can be shown in UTC, the organization's local time, or the recorded native
  form. The native form is the default for learners, because skew and time zones are part of
  the lesson.
- **Inspector**: **Native** view (AvaloniaEdit with XML, JSON, or log syntax highlighting,
  read-only), **Fields** (parsed table with copy), **Keys** (observable correlation keys with
  pivot counts), **Provenance** (instructor only: the causal chain to the scenario step).
- **Timeline**: ScottPlot density lanes per source. Brushing sets the time filter.
- **Detections**: scenario detections and saved queries with hit counts. Clicking one applies it.
- **Bookmarks and notes**: per record, exportable. Used as answers in Learn.

### 5.6 Learn

- **Catalog**: challenges by family, difficulty, duration, and completion state.
- **Challenge view**: a split layout with the briefing and questions on the left and the workbench
  on the right. Question inputs match the answer types (address field with validation,
  account picker that accepts several name forms, "use selected record" for record answers,
  ordering lists that can be reordered with the keyboard). Hints are revealed one level at a
  time, with the point cost shown beforehand.
- **Results**: per-question correctness, explanations, the ground-truth timeline, and the
  detections that would have found each step.

### 5.7 Replay

Setup form (sources, hosts, time range, target, framing, pacing, rebase, rate ceiling) with
the safety notices from M10. The live monitor shows the replay clock, records sent, rate,
errors with samples, and pause, resume, seek, and stop.

### 5.8 Content

Installed packs with version, digest, license, and validation state. Items by kind with
search. Item detail shows a rendered description and, for scenarios, the learner-safe
briefing. Diagnostics list with file, line, and column, plus a copy button. Install and remove
use the file picker and confirmation.

### 5.9 Settings and About

Data directory, appearance (theme: system, light, or dark; density: comfortable or compact;
UI font size), defaults (exports, posture, noise), replay targets (saved without secrets),
accessibility (reduce motion, high-contrast theme, focus outline thickness), instructor-mode
PIN, and About (version, `GeneratorEpoch`, licenses and attributions, synthetic-data notice,
and the statement that Veyra sends no telemetry).

## 6. Interaction patterns

| Pattern | Rule |
|---|---|
| Progress | Determinate when possible, always with text. Updates throttled to ≤ 10 per second |
| Cancellation | Every job is cancellable from its view and from the job center. The UI confirms when cancellation completes |
| Errors | Diagnostics show code, message, location, and help, with a "Copy details" action. Never a raw stack trace in the main UI. A "Technical details" expander links to the log |
| Empty states | Explain what belongs here and offer the next action |
| Confirmations | Only for destructive or outward-facing actions (delete, public replay target, reveal answers). The dialog names the object and the consequence |
| Notifications | Non-modal toasts for job completion with an action button. Also announced to assistive technology |
| Undo | Tag, note, and bookmark changes are undoable. Deletion is not, so it confirms |

**Keyboard shortcuts** (all also reachable through menus or the command palette):

| Shortcut | Action |
|---|---|
| Ctrl+K | Command palette |
| Ctrl+1 … Ctrl+7 | Navigation rail items |
| Alt+← / Alt+→ | Back and forward |
| F6 / Shift+F6 | Move focus between panes |
| Ctrl+F / Ctrl+Enter | Focus the query bar / run the query |
| Ctrl+B | Bookmark the selected record |
| Ctrl+Shift+P | Pivot from the selected record |
| Esc | Close dialog or popup |

## 7. Design system

| Area | Decision |
|---|---|
| Base theme | Semi.Avalonia (light and dark), extended with Veyra tokens. Ursa for additional controls ([ADR-0017](../adr/0017-gui-component-libraries.md)) |
| Tokens | Color (surface, content, accent, severity), typography scale, spacing scale (4-pixel grid), radii, elevation, motion durations. Defined once as resources. Controls use tokens only, never literal colors |
| Typography | Inter (Avalonia.Fonts.Inter) for UI text. An embedded monospace font for records (candidate: Cascadia Mono, SIL OFL 1.1, license file shipped). Tabular numerals in tables |
| Severity | Error, warning, information, and success each pair a color token with a distinct icon shape and a text label |
| Data visualization | Categorical palette safe for color-vision deficiencies (Okabe–Ito based), checked for contrast in both themes. Series are labeled directly where possible |
| Icons | One icon set with a permissive license (candidate: Fluent UI System Icons, MIT) embedded as vector geometry. Attribution in About |
| Density | Comfortable (default) and compact. Compact reduces row height and padding only, never font size below the user's setting |

## 8. Architecture

- **MVVM** with CommunityToolkit.Mvvm source generators (`[ObservableProperty]`,
  `[RelayCommand]`). View models depend on Application services only.
- **Compiled bindings** everywhere (`AvaloniaUseCompiledBindingsByDefault`). Reflection
  bindings fail the build check (M07-AT-5).
- **View location without reflection**: an explicit view-model-to-view registry (a generated
  `switch`), not name-convention lookup by reflection.
- **Navigation service** with typed routes and per-route state restoration.
- **Threading**: services run work on background threads. Progress is marshaled with
  `Dispatcher.UIThread.Post` and coalesced. View models never block on tasks.
- **Large data**: the results grid uses a paging collection over the index (keyset
  pagination by `(time, rid)`), so 10-million-record runs scroll smoothly. Charts query
  pre-aggregated buckets.
- **Persistence**: window state, dock layouts, query history, and preferences in
  `settings.json`. Workbench bookmarks and notes in `catalog.db`.
- **Runtime**: JIT with ReadyToRun ([ADR-0016](../adr/0016-gui-runtime-mode.md)). Native AOT for
  the GUI is a later option, not a requirement.

## 9. Accessibility

Target: **WCAG 2.2 level AA** for applicable criteria, on Windows, macOS, and Linux.

| Requirement | Implementation | Verification |
|---|---|---|
| Programmatic names and roles | `AutomationProperties.Name` (and `HelpText` where useful) on every interactive element, including icon-only buttons. Grids expose row and column headers | Automation-tree snapshot tests (headless) and screen-reader passes |
| Full keyboard operation | Logical tab order per screen, F6 pane cycling, no keyboard traps, visible focus on every focusable element, grid navigation with arrows, Home/End, Page Up/Down | Keyboard-only walkthrough of every flow in the release checklist |
| Focus visibility | Focus outline token at least 2 pixels, contrast ≥ 3:1 against adjacent colors, thicker option in settings | Visual snapshot tests |
| Contrast | Text ≥ 4.5:1 (≥ 3:1 for large text), UI components and graphics ≥ 3:1, in both themes and the high-contrast theme | Token contrast tests computed from theme resources |
| Color independence | Status, severity, diff, and chart series always carry text, icon shape, or pattern as well as color | Design review checklist and snapshot review |
| Text scaling | UI font size setting from 100% to 200% without loss of content or function. Layouts reflow, and tables scroll horizontally instead of truncating critical text | Snapshot tests at 100%, 150%, 200% |
| Motion | Respect the OS reduce-motion preference and a Veyra setting. No essential information conveyed by animation | Setting tests |
| Live updates | Job completion and validation results are announced. Progress announcements are throttled to avoid noise | Screen-reader passes |
| Time limits | Challenge timers can be disabled or extended in guided mode | Functional test |
| Assistive technology coverage | Windows (UI Automation, Narrator, NVDA) and macOS (VoiceOver) are release-blocking. Linux (AT-SPI, Orca) depends on Avalonia 12's support. It is verified in Phase 2, and a gap is documented as a known limitation if found | Manual screen-reader passes per release |

## 10. Performance budgets

| Interaction | Budget |
|---|---|
| Cold start to interactive Home | ≤ 2.5 s on the reference machine |
| Route change | ≤ 150 ms to first meaningful paint |
| Generation progress first visible | ≤ 250 ms after Generate (QA-4) |
| UI thread blocking | Never > 50 ms (QA-4) |
| Workbench query first page | ≤ 300 ms for indexed queries (M08-AT-4) |
| Grid scrolling | 60 frames per second target with 10 million indexed records |

## 11. Acceptance tests

M07-AT-1 to M07-AT-5, M08-AT-1 to M08-AT-5, and M09-AT-1 to M09-AT-4
([module specifications](../specifications/module-specifications.md)), plus:

| ID | Test |
|---|---|
| GUI-AT-1 | Every route in §4 renders in light, dark, and high-contrast themes without binding errors (headless) |
| GUI-AT-2 | Learner mode never shows labels, provenance, bindings, or answers on any screen (automation-tree scan for instructor-only markers) |
| GUI-AT-3 | Dock layout save and restore round-trips |
| GUI-AT-4 | Cancelling a generation from the job center stops it within 1 s and leaves a consistent run state |
| GUI-AT-5 | All shortcuts in §6 work and appear in the command palette |
