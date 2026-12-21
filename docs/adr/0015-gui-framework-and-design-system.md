# ADR-0015: GUI framework and design system

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [GUI information architecture §7–9](../architecture/06-gui-information-architecture.md#7-design-system), [dependency evaluation §3.7](../architecture/07-dependency-evaluation.md#37-gui), [ADR-0016](0016-gui-runtime-mode.md), [ADR-0017](0017-gui-component-libraries.md) |

## Context

The brief mandates Avalonia and CommunityToolkit.Mvvm. Visual quality and UX are the second
priority, after realism. The GUI must be dense enough for investigators, approachable for
learners, accessible (WCAG 2.2 AA), and consistent across Windows, Linux, and macOS.

## Decision

1. **Framework:** Avalonia **12.2.2** (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Fonts.Inter`).
2. **MVVM:** CommunityToolkit.Mvvm **8.4.2** with source generators (`[ObservableProperty]`,
   `[RelayCommand]`). View models depend only on Application services.
3. **Bindings:** compiled bindings by default (`AvaloniaUseCompiledBindingsByDefault=true`). A
   reflection binding fails the build check (M07-AT-5).
4. **View location:** an explicit, build-time view-model-to-view registry. No name-convention
   lookup by reflection.
5. **Design system:** Semi.Avalonia **12.2.0** as the base theme (light and dark), extended with
   Veyra design tokens:
   - color: surfaces, content, accent, severity;
   - typography scale and spacing (4-pixel grid);
   - radii, elevation, and motion durations.

   Controls reference tokens only, never literal colors. A high-contrast theme is derived from
   the same tokens.
6. **Typography:** Inter for UI text. An embedded monospace font for records, with a license that
   allows embedding (candidate: Cascadia Mono, SIL OFL 1.1). Tabular numerals in tables.
7. **Icons:** one permissively licensed vector icon set (candidate: Fluent UI System Icons, MIT),
   embedded as geometry, with attribution in About.
8. **Accessibility** requirements in [GUI §9](../architecture/06-gui-information-architecture.md#9-accessibility)
   are release criteria, not goals.

## Alternatives considered

- **FluentAvaloniaUI** (MIT) as the base theme. A good Windows-like look, but Semi and Ursa
  together cover more of the controls Veyra needs (forms, tags, timelines, badges) with one
  visual language.
- **Avalonia's built-in Fluent theme only.** Viable, but Veyra would have to build many controls
  and a token system on its own.
- **ReactiveUI.** A heavier reactive model than Veyra needs. The brief mandates
  CommunityToolkit.Mvvm.

## Consequences

- Theme and token work happens early (Phase 2) and pays off across every screen.
- Font and icon licenses must be checked and shipped in third-party notices.

## Verification

- Headless render tests of every route in light, dark, and high-contrast themes (GUI-AT-1).
- Token contrast tests computed from theme resources (GUI §9).
- G0.4 GUI spike.
