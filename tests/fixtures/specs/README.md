# Run Specification Fixtures

Place deterministic run specification fixtures here for invariant, correlation, determinism, and validation tests (see `docs/architecture/09-testing-and-validation.md` §3 and §4.3).

- Use fixed seeds and minimal simulation horizons so PR tests stay fast.
- Do not include wall-clock timestamps, real-world domains/IPs outside reserved ranges, or raw third-party logs.
