# ADR-0007: Embedded time-zone rules

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Simulation engine §3](../architecture/04-simulation-engine.md#3-time), [ADR-0006](0006-deterministic-generation.md), [content packs §7](../specifications/content-packs.md#7-catalogs-with-temporal-validity) |

## Context

Simulated organizations live in real time zones with daylight saving time. Behaviors are
scheduled in local business hours, and many sources record local time (Windows event rendering
in some tools, syslog on some distributions, application logs). `TimeZoneInfo` depends on the
operating system's data: Windows uses its own registry-based zones, while Linux and macOS use
IANA tzdata of whatever version is installed. Results would differ between machines and over
time, which breaks determinism. Windows artifacts also need Windows zone IDs and display names,
while Linux and cloud artifacts need IANA IDs.

## Decision

1. Time-zone rules are **content**: a `TimeZoneCatalog` in the built-in pack lists each zone's
   IANA ID, Windows ID, display name, and dated rule segments as POSIX TZ strings
   (POSIX.1-2017 §8.3).
2. Core's `TimeZoneRules` evaluates these rules. `TimeZoneInfo` is banned in deterministic
   projects.
3. Local-time resolution is explicit: a gap shifts forward by the gap length (`ShiftForward`)
   and an overlap takes the first occurrence (`Earlier`), unless content opts into `Later` or
   `Both` for platform-specific schedulers.
4. The catalog records its source (the tzdb release it was derived from) and retrieval date as
   dataset provenance, and it is covered by catalog temporal validity.
5. **NodaTime** is used **only in tests** as an independent oracle. Every catalog zone is compared
   with NodaTime's embedded tzdb for every transition from 2007 to 2040.

## Alternatives considered

- **`TimeZoneInfo` with OS data.** Rejected: nondeterministic across machines and over time, and
  Windows and IANA IDs need mapping anyway.
- **NodaTime in product code.** Rejected: Core must have no third-party dependencies
  ([ADR-0004](0004-core-isolation.md)), and NodaTime's embedded tzdb would still tie output to a
  package version instead of a content version.
- **UTC only.** Rejected: local business hours and DST are central to realism and to teaching
  timeline analysis.

## Consequences

- Rule updates (for example a country changing its DST rules) are content updates with a new
  pack version, so they flow into the content lock and determinism key.
- Historical rules beyond the catalog's segments are not modeled. Runs outside the validity range
  fail with VY2101 unless projected versions are explicitly allowed.

## Verification

- The oracle test against NodaTime (2007–2040, every catalog zone and transition).
- Property tests for gap and overlap resolution.
- Determinism tests across operating systems with different installed tzdata.
