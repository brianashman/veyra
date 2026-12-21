# Synthetic Data Policy

| | |
|---|---|
| Status | Proposed. §4.3 contains a decision for the repository owner |
| Scope | All generated artifacts, all content packs (built-in and third-party), all documentation examples |
| Owners | AG-19 Quality & Realism Lab (policy, lint rules, reviews), AG-09 Content System (lint engine), AG-08 Scenarios (activity reviews) |
| Decision | [ADR-0022](../adr/0022-synthetic-data-policy.md) |

---

## 1. Purpose

Veyra produces artifacts that look like real enterprise data and real intrusions. This policy
keeps them **entirely synthetic and incapable of harm**:

- No real organization, person, infrastructure, credential, or indicator is depicted.
- No artifact gives anyone a working offensive capability.
- Formats are real. Substance is fictional.

Realism remains the first priority **within** these limits. Where a limit costs realism,
this document says so and explains the trade-off.

## 2. Principles

| # | Principle |
|---|---|
| P1 | **Synthetic by construction.** Identities, addresses, names, and content are generated from reserved namespaces and curated datasets. They are never copied from real environments |
| P2 | **Real formats, fictional substance.** Log schemas, protocol constants, OS paths, and built-in tool names are real, because they are what learners must recognize |
| P3 | **Effects, not capabilities.** Malicious activity exists only as the telemetry and evidence of its effects. There are no working payloads, exploits, malware, or credential-theft implementations |
| P4 | **No impersonation.** No real brand is impersonated, no real person is depicted, and no real threat group or malware family is named as the simulated adversary |
| P5 | **Defense-oriented.** Every scenario exists to teach detection, investigation, or remediation |
| P6 | **Enforced, not trusted.** Lint rules (§7) check content and generated output, and reviews (§10) cover what lint cannot |

## 3. Reserved namespaces

### 3.1 Network addresses

| Use | Range | Reference |
|---|---|---|
| Internal IPv4 | `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16` | RFC 1918 |
| ISP CGNAT and VPN pools (when modeled) | `100.64.0.0/10` | RFC 6598 |
| External IPv4 (the **synthetic Internet registry**) | `192.0.2.0/24`, `198.51.100.0/24`, `203.0.113.0/24` (documentation), `198.18.0.0/15` (benchmarking, for bulk Internet hosts) | RFC 5737, RFC 2544 |
| Internal IPv6 | ULA `fd00::/8` with a random 40-bit global ID per organization | RFC 4193 |
| External IPv6 | `2001:db8::/32`, `3fff::/20` | RFC 3849, RFC 9637 |
| Autonomous system numbers | AS64496–AS64511, AS65536–AS65551 | RFC 5398 |

The registry assigns external blocks to synthetic parties (cloud providers, ISPs, adversary
hosting, partners) so that addresses behave consistently: one party's addresses cluster,
and geolocation and ASN data agree with the assignment. **No other public address may appear
in any artifact.** The only exception is platform-intrinsic resolution under §4.3 option B,
which is not the default.

### 3.2 Names

| Use | Namespace | Example |
|---|---|---|
| Internal AD and DNS names | `.internal` (reserved by ICANN for private use) | `corp.harborview.internal` |
| An organization's public domains and email | Second-level names under `.example` | `harborview.example` |
| Third parties (vendors, partners, look-alikes) | `.example` | `vendorhub.example`, `harborvlew.example` |
| Test infrastructure inside scenarios | `.test` | `build-cache.test` |
| Deliberately invalid references | `.invalid` | `schemas.veyra.invalid` |
| Organization-specific labels inside real platform namespaces | Label plus a collision-resistant marker `vx` and 4 hex characters | `harborviewvx3f2a.onmicrosoft.com` |

Real platform namespaces (for example `onmicrosoft.com`) appear only where the platform
mandates them, and only with the marker. The marker makes collision with a real tenant
improbable and recognizable.

### 3.3 Other identifiers

| Identifier | Rule |
|---|---|
| Telephone numbers | Fictional ranges only: North America `+1 NXX-555-0100` to `-0199`. United Kingdom: Ofcom drama ranges (for example `020 7946 0000–0999`, `01632 960000–960999`, `07700 900000–900999`). Countries without published fictional ranges get no phone numbers |
| Postal addresses | Fictional street names from datasets, combined with real city and country names for geolocation realism. No real street and number combinations |
| Government identifiers (SSN and equivalents) | Only values from ranges that are never issued (for US SSNs, area numbers `000`, `666`, or `900–999`) |
| Payment card numbers | Only publicly documented test numbers from card-network test ranges |
| Cloud account and tenant IDs | Random values in the platform's format (12-digit AWS account IDs, GUID tenant IDs), checked against a deny list of publicly known service-owned accounts |
| MAC addresses | Real vendor OUIs (§4.1) with random device parts, or locally administered addresses for virtual machines |
| Medical record numbers and patient data | Synthetic only. Patients are generated people. No real clinical records are copied |

## 4. Real-world references

### 4.1 Allowed: platform-intrinsic facts

These are part of the formats learners must recognize. Using them depicts no real
organization's data:

- Operating system, software, and service names and versions (Windows 11 24H2, Ubuntu
  24.04, OpenSSH 9.6, a browser and its version), install paths, executable names, service
  names, registry paths, and their documented behavior.
- Built-in administration tools and their command lines (`net.exe`, `whoami.exe`,
  `nltest.exe`, `vssadmin.exe`, `ssh`, `sudo`).
- Protocol constants, well-known ports, well-known SIDs and RIDs, Windows status codes, Kerberos
  error codes, HTTP status codes, and AADSTS error codes.
- Platform service identities that appear in platform logs: cloud service principals
  (`ec2.amazonaws.com`), first-party application IDs, cloud region names, and the
  identity provider endpoints that a platform's own sign-in logs name.
- Hardware vendor OUIs, CPU and device model names from the hardware catalog.
- Countries, regions, and cities for sign-in geolocation and site locations.
- MITRE ATT&CK technique IDs and names, with attribution.
- Public CVE identifiers in vulnerability-scanner findings and patch inventories, **without**
  exploit details.

### 4.2 Prohibited

- Any real organization as the simulated organization, a victim, a vendor, a partner, a
  customer, or an adversary.
- Any real person, including public figures, as a simulated person.
- Real threat-actor names and real malware family names for the simulated adversary and
  its tools. Adversary tools are **fictional** (`rdp-spray-tool-a`, fictional implant
  family names). Instructor notes may say which ATT&CK techniques the behavior represents.
- Real indicators of compromise: hashes, IP addresses, domains, URLs, certificate
  thumbprints, or wallet addresses from threat intelligence.
- Impersonation of real brands, including phishing pages, sender names, or logos of real
  companies. Phishing pretexts impersonate **fictional** vendors and services from the
  organization's knowledge graph.
- Registered real domains and real public IP addresses for anything an artifact could lead a
  reader to contact.

### 4.3 Decision for the owner: background Internet destinations

Benign browsing and SaaS use generate DNS, proxy, and firewall records with destination
names. Real logs are full of well-known sites. The options are:

| Option | Description | Realism | Risk |
|---|---|---|---|
| **A (proposed default)** | **Hybrid.** Platform-intrinsic endpoints that the OS and platform software contact on their own (update services, time servers, identity providers, certificate revocation) are real names, resolved to synthetic addresses. User browsing goes to a curated fictional Internet (`dailyledger-news.example`, `vendorhub.example`) | Good for platform traffic, lower for browsing | Minimal: no real third-party site appears as browsed |
| B | Option A plus a curated list of very popular, benign destinations (search, news, collaboration SaaS) as real names resolved to synthetic addresses | High | Real brands appear in user-browsing logs. They are never impersonated or depicted with content |
| C | Everything fictional, including platform endpoints | Low: OS update traffic to fictional names is visibly wrong | None |

Option A is specified throughout these documents. Choosing B later requires an ADR-0022
amendment and an extra lint mode. It changes no other contracts.

## 5. No capability: rules for malicious activity

| Rule | Statement |
|---|---|
| NC-1 | Veyra never writes executable binaries (PE, ELF, Mach-O), shellcode, or macro-enabled documents. Assets and generated files with executable magic bytes, or encoded blobs that decode to them, are rejected (VY1505) |
| NC-2 | Malicious files are **inert surrogates**: files with realistic names, sizes, timestamps, and synthetic hashes. Their content is a clear training marker, or a script whose functional parts are replaced by non-operative stubs |
| NC-3 | Command lines of built-in OS tools may appear as real attackers use them (they are documented in public detection guidance). Command lines that fetch from real locations, or that decode to working malicious code, may not. Encoded PowerShell in artifacts decodes to inert surrogate text |
| NC-4 | Script assets are scanned for working offensive constructs: download-and-execute chains, reflective loading, memory-injection API sequences, security-tool tampering, and credential-material access routines. Matches are errors (VY1513) and require reviewer sign-off to clear as false positives |
| NC-5 | Web attack traffic uses generic textbook probe patterns against the fictional application. Strings specific to a real product vulnerability (CVE-specific exploit requests) are prohibited |
| NC-6 | Ransomware-like scenarios transform files with a deterministic **non-cryptographic** marker transformation. No keys exist. Ransom notes are clearly marked training notes with no real payment addresses, contact channels, or onion addresses |
| NC-7 | Phishing artifacts are static. Landing-page evidence is a non-functional snapshot without form submission targets. Email attachments are surrogates per NC-2 |
| NC-8 | Credential-access scenarios produce the **telemetry** of access attempts (for example process access to LSASS recorded by Sysmon 10, or ticket requests on a DC). They never produce credential material |
| NC-9 | Generated scripts and documents are never executed or opened automatically by Veyra, its tests, or its CI |

## 6. Credentials and secrets

| Rule | Statement |
|---|---|
| CS-1 | Veyra stores **no password text**. Passwords are `PasswordState` values: strength, pattern family, compromised flag |
| CS-2 | If a learning objective needs a concrete secret value (for example "find the password in the deployment script on the share"), the value is generated per run from a synthetic pattern, placed only where the scenario puts it, and recorded in the answer key. It is never drawn from real breach corpora or password lists |
| CS-3 | Veyra never generates password hashes, Kerberos keys, ticket blobs, or other cryptographic material derived from any password. Formats that need such fields (for example `/etc/shadow` in Linux evidence) receive structurally valid-looking values derived from random bytes. They correspond to no password |
| CS-4 | Token-shaped values (API keys, access tokens, connection strings) use the provider's prefix and character set, but where providers embed checksums, the checksum is deliberately invalid. Long-term secret access keys never appear. Access key **identifiers** appear where logs record them |
| CS-5 | No private keys. Certificates appear as metadata (subject, issuer, validity, synthetic thumbprint), not as key material |
| CS-6 | Software file hashes are `HMAC-SHA256` values under a fixed, published Veyra catalog key ([event correlation §3.2](event-correlation.md#32-native-identifier-allocation)). They are stable and correspond to no real file |
| CS-7 | Content packs must not contain secret-shaped strings beyond CS-2 placeholders. Lint detects provider prefixes and high-entropy tokens (VY1506) and PEM private-key blocks (VY1507) |
| CS-8 | Generated runs are excluded from source control by default (`/runs/` in `.gitignore`), so secret scanners never see run outputs in the repository |

## 7. Safety lint

The same rule set runs on content packs (load time and CI) and on generated artifacts (run
validation stage). The diagnostic's `stage` field distinguishes the two.

| Code | Rule |
|---|---|
| VY1501 | Public IPv4 or IPv6 address outside §3.1 |
| VY1502 | Domain name outside §3.2 and the platform-intrinsic allow list |
| VY1503 | Email address with a domain outside §3.2 |
| VY1504 | Telephone number outside the fictional ranges |
| VY1505 | Executable magic bytes in an asset, or an encoded blob (base64, hex, PowerShell `-EncodedCommand`) that decodes to them |
| VY1506 | Secret-shaped string (provider prefix or entropy rule) |
| VY1507 | PEM private key block |
| VY1508 | Real malware-family or offensive-tool name outside instructor notes (deny list) |
| VY1509 | Real brand name in phishing or impersonation templates (deny list) |
| VY1510 | URL with a domain outside §3.2 and the allow list |
| VY1511 | Cryptocurrency wallet address pattern |
| VY1512 | Onion service address |
| VY1513 | Working offensive script construct (NC-4) |
| VY1514 | Macro-enabled or active-content document format |
| VY1515 | Cloud account ID on the deny list |
| VY1516 | Government identifier in an issued range |
| VY1517 | Payment card number that is not a documented test number |

Allow and deny lists live in the built-in pack (`catalogs/safety/`) and are reviewed by
AG-19. Third-party packs cannot weaken them.

## 8. Notices and labeling

- Every run directory and every learner or instructor bundle contains
  `SYNTHETIC-DATA-NOTICE.txt`. It states that all content is synthetic, generated by Veyra,
  and refers to no real organization or person.
- Native formats are not modified to carry notices, because that would break source
  fidelity. The notice lives beside the data.
- The GUI shows the synthetic-data notice on first run and in About.

## 9. Sensitive domains

The hospital, school, and law-firm blueprints contain synthetic patients, students, and
clients. Their records use realistic structures (for example HL7-like message metadata,
grade records, matter numbers) with generated people only. No real clinical, educational,
or legal records are copied, and no real case is depicted.

## 10. Review process

1. Every content change runs the safety lint in CI. Errors block the merge.
2. New activities, script assets, and phishing or ransomware-family scenarios require review
   by AG-19 against this policy, recorded in the pull request.
3. Suspected violations found after release are fixed with priority, and the affected pack
   version is withdrawn from the built-in set.

## 11. Acceptance tests

| ID | Test |
|---|---|
| SP-AT-01 | Each lint rule in §7 has positive and negative fixtures |
| SP-AT-02 | All golden runs pass the generated-artifact scan with zero safety diagnostics |
| SP-AT-03 | Property test: the synthetic Internet registry never emits an address outside §3.1 |
| SP-AT-04 | The QA-7 fixture (real public IP plus a base64 PE header in a pack) fails with VY1501 and VY1505 |
| SP-AT-05 | Every run directory and bundle contains the notice file |
