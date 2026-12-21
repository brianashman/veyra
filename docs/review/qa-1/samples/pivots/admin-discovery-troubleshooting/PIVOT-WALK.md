# Pivot walk: Administrator discovery commands during troubleshooting

Posture: `veyra.core/baseline-recommended`. Walk the steps in order from the first observable artifact to the last; record each break as a finding.

## Timeline

| Step | Label | Start (UTC) | End (UTC) | Outcome |
|---|---|---|---|---|
| session (benign.remote-session.rdp) | BenignSuspicious | 2026-03-03T19:27:46.5992326Z | 2026-03-03T20:12:23.8673936Z | success |
| discovery (benign.discovery.commands) | BenignSuspicious | 2026-03-03T19:29:10.6010311Z | 2026-03-03T19:32:10.4948715Z | success |

## Expectations and the records that satisfy them

| Expectation | Source | Status | Count | First record | Last record |
|---|---|---|---|---|---|
| e-internal-logon (step session) | windows.security | Met | 1 (eq 1) | `r-000003-000042887f` | `r-000003-000042887f` |
| e-discovery-processes (step discovery) | windows.sysmon | Met | 9 (gte 7) | `r-000004-000003f89d` | `r-000004-000003f8ad` |

## Questions and resolved answers

| Question | Answer | Evidence records |
|---|---|---|
| Which account ran the discovery commands? | it.admin |  |
| From which host did the account connect to the remote desktop server? | BIR-WS-0001 |  |
| What was the first command line the account ran in the session? | ipconfig /all |  |
| Does this activity need an incident response? | n | r-000003-000042887f |

The records named above are rendered natively under `pivot-records/exports/native/`. Records are identified by `r-<sink>-<sequence>`; the native coordinates are the host, channel and `EventRecordID` (Windows), the `uid` (Zeek) or the line (filterlog).
