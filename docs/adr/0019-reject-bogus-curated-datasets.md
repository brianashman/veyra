# ADR-0019: Reject Bogus; use curated datasets

| | |
|---|---|
| Status | Proposed |
| Date | 2026-12-21 |
| Deciders | Project owner (approval pending) |
| Related | [Content packs §6 and §8](../specifications/content-packs.md#6-datasets), [synthetic data policy](../specifications/synthetic-data-policy.md), [ADR-0006](0006-deterministic-generation.md) |

## Context

Veyra generates thousands of people, accounts, hosts, documents, and messages. Bogus (MIT) is
the most popular .NET fake-data library and was listed as a candidate. Veyra's needs differ
from typical test-data generation:

- output must be realistic enough that learners cannot tell it is filler;
- it must be identical across platforms and over time for the same inputs;
- every data source must have known provenance and a redistributable license.

## Decision

1. **Bogus is not used** anywhere in Veyra, including tests.
2. Names, titles, departments, vocabularies, and similar data come from **curated datasets** in
   content packs. Each dataset declares source, license, retrieval date, and transformation
   (DS-1 to DS-7). Sampling uses Veyra's deterministic random streams and alias tables built in
   file order.
3. Realism is measured: anti-repetition metrics AR-1 to AR-8 and authoring requirements AQ-1 to
   AQ-5 are validation rules, and placeholder-like content fails validation.
4. Time-aware sampling: datasets carry temporal columns, so a person born in 1992 does not get a
   name that became common only after 2005.

## Alternatives considered

- **Bogus with a fixed seed.** Rejected for four reasons:
  - its output depends on its bundled datasets and algorithms, which can change between
    versions, and that breaks determinism across upgrades;
  - its locale data is generic and repeats visibly at Veyra's scale;
  - `Faker<T>` populates objects by reflection, which conflicts with AOT;
  - its data carries no per-item provenance.

  Its last release was on 2025-10-26.
- **Other fake-data libraries.** The same structural problems: realism and provenance cannot
  come from a generic library.

## Consequences

- Building datasets is content work for AG-10, reviewed by AG-19. It is a real cost, and it is
  the right place to spend effort given that realism is the first priority.
- Dataset updates are versioned content changes that flow into the content lock.

## Verification

- Dataset validation rules DS-1 to DS-7 (VY14xx) and anti-repetition metrics in every
  validation report.
- A package policy check: `Bogus` must not appear in any restored closure.
