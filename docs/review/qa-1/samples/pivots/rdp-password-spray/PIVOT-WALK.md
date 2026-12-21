# Pivot walk: Password spray against an exposed remote desktop

Posture: `veyra.core/baseline-recommended`. Walk the steps in order from the first observable artifact to the last; record each break as a finding.

## Timeline

| Step | Label | Start (UTC) | End (UTC) | Outcome |
|---|---|---|---|---|
| spray (adversary.credential-spray.rdp-nla) | Malicious | 2026-03-04T01:54:42.7850500Z | 2026-03-05T06:55:48.1506923Z | success |
| initial-access (adversary.remote-session.rdp) | Malicious | 2026-03-06T08:38:50.3531403Z | 2026-03-06T09:12:14.3956824Z | success |
| discovery (adversary.discovery.commands) | Malicious | 2026-03-06T08:39:41.8336016Z | 2026-03-06T08:41:22.5113246Z | success |

## Expectations and the records that satisfy them

| Expectation | Source | Status | Count | First record | Last record |
|---|---|---|---|---|---|
| e-firewall-inbound (step spray) | firewall.pfsense | Met | 278 (gte 1) | `r-000008-0000000087` | `r-000008-00000001c4` |
| e-spray-failures (step spray) | windows.security | Met | 277 (gte 40) | `r-000003-0000428881` | `r-000003-000042899c` |
| e-dc-validation (step spray) | windows.security | Met | 278 (gte 30) | `r-000000-000022f36a` | `r-000000-000022f49c` |
| e-remote-logon (step initial-access) | windows.security | Met | 1 (eq 1) | `r-000003-00004289a5` | `r-000003-00004289a5` |
| e-rdp-session (step initial-access) | windows.terminalservices | Met | 1 (eq 1) | `r-000007-0000001ed1` | `r-000007-0000001ed1` |
| e-discovery-processes (step discovery) | windows.sysmon | Met | 8 (gte 6) | `r-000004-000003f8df` | `r-000004-000003f8ed` |

## Questions and resolved answers

| Question | Answer | Evidence records |
|---|---|---|
| Which external IP address conducted the password spray? | 198.51.100.85 |  |
| How many distinct account names were attempted against the server by that address? | 35 |  |
| Which account was compromised? | talia.lund |  |
| Select the event that records the intruder's remote interactive logon after the spray. | r-000003-00004289a5 | r-000003-00004289a5 |
| From which address did the intruder later connect interactively? | 198.51.100.207 |  |
| What did the intruder do first after logging on interactively? | b | r-000004-000003f8df |
| Which configuration weakness made the intrusion possible? | net.rdp-exposed-to-internet |  |
| Which ATT&CK technique best describes the credential attack? | t2 |  |

The records named above are rendered natively under `pivot-records/exports/native/`. Records are identified by `r-<sink>-<sequence>`; the native coordinates are the host, channel and `EventRecordID` (Windows), the `uid` (Zeek) or the line (filterlog).
