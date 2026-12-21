# Test Content Pack Fixtures

Place minimal synthetic content packs here for content validation, schema, and loader tests (see `docs/architecture/09-testing-and-validation.md` §3 and §4.7).

- Include deliberately invalid packs (e.g., bad YAML profile, broken references, safety lint violations) to assert exact diagnostic codes and source locations.
- Packs must contain synthetic data only; never include malware, active payloads, real credentials, or third-party corpora.
- Remember that files inside packs are hashed byte-for-byte; keep LF line endings unless a fixture intentionally tests CR rejection.
