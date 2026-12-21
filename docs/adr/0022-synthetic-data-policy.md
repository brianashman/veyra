# ADR-0022: Synthetic data policy

| | |
|---|---|
| Status | Proposed. **§4.3 of the policy is an open owner decision** |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Synthetic data policy](../specifications/synthetic-data-policy.md), [ADR-0021](0021-data-only-content-packs.md) |

## Context

The brief requires that all outputs remain synthetic, that scenarios are telemetry and evidence
only, and that Veyra never implements malware, exploits, or working payloads. Realistic logs
nevertheless contain IP addresses, domains, people's names, phone numbers, account identifiers,
command lines, and references to real software. Each one could collide with a real person,
organization, or network, or could become usable attack material.

## Decision

1. The [synthetic data policy](../specifications/synthetic-data-policy.md) is **normative** for all
   code, content, tests, and documentation.
2. **Reserved namespaces** are used for every identifier that could collide with reality:
   - IPv4: documentation and benchmarking ranges;
   - IPv6: documentation prefixes;
   - documentation ASNs (RFC 5398);
   - `.internal` for directory domains and `.example`, `.test`, `.invalid` for public names;
   - fictional telephone ranges and never-issued national identifier ranges.
3. **Real-world references** are limited to platform-intrinsic facts (operating system
   components, built-in tools, protocol and product names as software). The prohibited list in
   policy §4.2 applies.
4. **No capability:** rules NC-1 to NC-9. Malicious files are inert surrogates. Encoded commands
   decode to inert text. Ransomware-like scenarios use non-cryptographic marker transformations.
   Credential-access scenarios produce telemetry, never credential material. Nothing generated
   is executed or opened automatically.
5. **Credentials and secrets:** rules CS-1 to CS-8.
6. The **safety lint** (VY1501–VY1517) runs on all content and generated output. Its errors block
   use and cannot be disabled by content.
7. Every output folder and bundle includes `SYNTHETIC-DATA-NOTICE.txt`.
8. **Owner decision (policy §4.3), background Internet destinations:**
   - **Option A (proposed default):** platform-intrinsic endpoints use real names resolved to
     synthetic addresses, and user browsing goes to a curated fictional Internet.
   - **Option B:** Option A plus popular real destinations for user browsing.
   - **Option C:** everything fictional.

   The documents specify Option A. Choosing B requires an amendment to this ADR and an extra
   lint mode.

## Alternatives considered

- **Random public-looking addresses and invented domains without reservation.** Rejected:
  collisions with real networks and organizations are likely at Veyra's volumes.
- **Option C everywhere.** Rejected as the default: OS update and time traffic to fictional names
  is visibly wrong to experienced analysts.
- **Review only, no lint.** Rejected: unenforceable at scale and for third-party packs.

## Consequences

- **A deliberate realism trade-off.** Experienced analysts may recognize documentation address
  ranges. The policy accepts this to guarantee that no real network is implicated.
- Content authoring must use the reserved namespaces and pass the lint.
- Security reviews of scenario content (AG-19) are part of the release process.

## Verification

- SP-AT-01 to SP-AT-05; lint runs on built-in content and golden outputs in CI.
- The learner-bundle scanner (EX-AT-04).
