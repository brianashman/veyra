# Test Fixtures

This directory holds static, deterministic inputs used by `Veyra.Tests`.

## Layout

| Folder | Purpose |
|---|---|
| `specs/` | Run specifications for invariant, correlation, determinism, and smoke tests. |
| `packs/` | Test content packs, including deliberately invalid packs with expected diagnostics. |
| `reference/` | Minimal structure fixtures reduced from team-owned reference captures (E2 evidence). |

## Policy

- All fixtures must follow the synthetic data policy (`docs/specifications/synthetic-data-policy.md`).
- **Never** commit raw third-party logs, malware, exploit code, credentials, personal data, or licensed corpora.
- Text fixtures use UTF-8 without BOM and LF line endings (unless testing explicit CRLF or invalid-encoding rejection).
- Keep fixtures small and focused so PR tests stay fast.
