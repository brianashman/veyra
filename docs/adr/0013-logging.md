# ADR-0013: Logging

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Architecture §9.4](../architecture/01-architecture-overview.md#94-logging), [dependency evaluation §3.4](../architecture/07-dependency-evaluation.md#34-logging-and-dependency-injection), [AOT report](../architecture/08-native-aot-compatibility.md) |

## Context

Veyra needs operational logs for troubleshooting: job lifecycle, content loading, IO errors,
and timings. These are distinct from the synthetic logs Veyra generates. The logging stack must
be AOT-safe in the CLI, fast, and unable to leak generated content or user data into places
users do not expect.

## Decision

1. The API is **Microsoft.Extensions.Logging** with **source-generated `[LoggerMessage]`**
   methods (CA1848 is an error).
2. **Veyra.Core does not log.** It reports through diagnostics and progress types.
3. Operational logs go to rolling files in `<data-dir>/logs/`, rolled daily and at 10 MiB,
   keeping the last 14 files. **Serilog 4.4.2 with Serilog.Sinks.File 8.0.0 and
   Serilog.Extensions.Logging 10.0.0** provides the file sink, configured in code only.
4. Serilog is **provisional**. If gate G0.3 shows trim or AOT warnings in its satellites, an
   in-house rolling-file `ILoggerProvider` replaces it without changing any logging call site.
5. **Content rules.** Logs contain identifiers (run ID, record ID, content ID), counts, timings,
   paths inside the data directory, and diagnostics. They never contain generated record
   content, answer keys, replay credentials, or settings values marked secret.
6. Default level: Information for the GUI and Warning for the CLI. `--log-level` and
   `VEYRA_LOG_LEVEL` override. CLI log output goes to the file only, never to standard output.

## Alternatives considered

- **Serilog as the primary API.** Rejected: Microsoft.Extensions.Logging is the common
  abstraction, and keeping Serilog behind it makes the provisional choice reversible.
- **NLog.** Viable, but not evaluated in depth: the logging API is abstracted, and Veyra needs only a rolling-file sink.
- **In-house provider from day one.** Kept as the fallback. Serilog's file sink is mature, and
  rolling, retention, and concurrency are easy to get wrong.

## Consequences

- Swapping the sink is a composition change in Infrastructure only.
- Logs are safe to attach to bug reports by default.

## Verification

- G0.3 for the Serilog closure.
- A test that runs a generation with logging at Trace and scans the log files for record
  content and answer-key strings (none allowed).
