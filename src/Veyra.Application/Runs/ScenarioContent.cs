using System;
using System.Collections.Immutable;
using Veyra.Core.Scenarios;

namespace Veyra.Application.Runs;

/// <summary>One learner question with its instructor answer and the scenario steps that hold the evidence.</summary>
/// <param name="Id">Question identifier.</param>
/// <param name="Text">Question text shown to learners.</param>
/// <param name="Answer">The expected answer.</param>
/// <param name="EvidenceSteps">Scenario steps whose records support the answer.</param>
public sealed record QuestionItem(string Id, string Text, string Answer, ImmutableArray<string> EvidenceSteps);

/// <summary>Descriptive content of the Phase 1 scenarios: titles, briefings, questions and misconfigurations.</summary>
public static class ScenarioContent
{
    /// <summary>Gets the display title of a scenario.</summary>
    /// <param name="scenarioId">Scenario identifier.</param>
    /// <returns>The title.</returns>
    public static string Title(string scenarioId) => scenarioId switch
    {
        ScenarioIds.RdpPasswordSpray => "Exposed RDP password spray",
        ScenarioIds.StaleMobileLockouts => "Account lockouts from a stale mobile credential",
        ScenarioIds.AdminDiscovery => "Administrator discovery commands during troubleshooting",
        _ => scenarioId,
    };

    /// <summary>Gets a one-paragraph summary for listings.</summary>
    /// <param name="scenarioId">Scenario identifier.</param>
    /// <returns>The summary.</returns>
    public static string Summary(string scenarioId) => scenarioId switch
    {
        ScenarioIds.RdpPasswordSpray => "An adversary sprays a few common password patterns across many accounts through a Remote Desktop gateway exposed to the Internet and logs on with one weak account.",
        ScenarioIds.StaleMobileLockouts => "A phone keeps authenticating with an old password, repeatedly locking an employee's account. The help desk unlocks it several times. Benign twin of the spray scenario.",
        ScenarioIds.AdminDiscovery => "An administrator connects to the remote desktop server and runs network and account discovery commands while troubleshooting. Benign look-alike of post-compromise discovery.",
        _ => string.Empty,
    };

    /// <summary>Gets the learner briefing.</summary>
    /// <param name="summary">The run summary.</param>
    /// <param name="timeZoneName">The organization's local time zone name.</param>
    /// <returns>Markdown text.</returns>
    public static string Briefing(RunSummary summary, string timeZoneName)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return $"""
            # Briefing

            You are a security analyst at **{summary.Organization}**, a small business with about {summary.Specification.Employees} employees
            and the Active Directory domain `{summary.DnsDomain}`. The company runs a domain controller, a remote desktop server that
            employees can reach from home, an edge firewall, and workstations. A network sensor records DNS.

            The telemetry covers {summary.Specification.Days} day(s) starting {summary.Specification.WindowStart} (UTC).
            Business hours are local time in {timeZoneName}. Host clocks are not perfectly synchronized.

            ## Sources

            - `windows.security`, `windows.sysmon`, `windows.terminalservices`, `windows.system` (per host)
            - `dns.zeek` (network sensor)
            - `firewall.pfsense` (edge firewall)

            ## Your task

            Review the logs and answer the questions in `questions.json`. Cite the evidence behind each answer. Some activity in the
            data is unusual but harmless. Decide what is and what is not a problem, and say why.

            All data is synthetic. Addresses are private or reserved documentation ranges, and the organization does not exist.
            """.ReplaceLineEndings("\n");
    }

    /// <summary>Builds the question set from the scenario's ground-truth facts.</summary>
    /// <param name="summary">The run summary.</param>
    /// <returns>The questions with answers.</returns>
    public static ImmutableArray<QuestionItem> Questions(RunSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        string F(string key)
        {
            foreach (ScenarioFact fact in summary.Facts)
            {
                if (fact.Key == key)
                {
                    return fact.Value;
                }
            }

            return string.Empty;
        }

        switch (summary.Specification.ScenarioId)
        {
            case ScenarioIds.RdpPasswordSpray:
                return
                [
                    new("Q1", "Which external IP address generated the repeated failed logons against many different accounts?", F("source_address"), ["password-guess"]),
                    new("Q2", "Which host did the failed logons target?", F("target_host"), ["password-guess"]),
                    new("Q3", "Which account was compromised by the spray?", F("compromised_account"), ["credential-success"]),
                    new("Q4", "At what time (UTC) did the first successful logon from the attacking address occur?", F("first_success"), ["credential-success"]),
                    new("Q5", "From which external address did the operator later connect with the compromised account?", F("operator_address"), ["interactive-login"]),
                    new("Q6", "Which MITRE ATT&CK sub-technique does the failed-logon pattern match?", F("technique"), ["password-guess"]),
                    new("Q7", "Which commands did the operator run after logging on?", "whoami, hostname, ipconfig /all, net user", ["discovery"]),
                ];
            case ScenarioIds.StaleMobileLockouts:
                return
                [
                    new("Q1", "Which account was repeatedly locked out?", F("affected_account"), ["stale-credential-retry"]),
                    new("Q2", "Which device address is generating the failed authentications?", F("device_address"), ["stale-credential-retry"]),
                    new("Q3", "Is this activity malicious? Explain the most likely root cause.", F("root_cause"), ["stale-credential-retry"]),
                    new("Q4", "Who unlocked the account, and from where did they authenticate?", "the IT administrator account", ["helpdesk-unlock"]),
                ];
            default:
                return
                [
                    new("Q1", "Which account ran the discovery commands?", F("administrator_account"), ["troubleshooting-commands"]),
                    new("Q2", "From which host did the account connect to the remote desktop server?", F("source_host"), ["admin-remote-session"]),
                    new("Q3", "Is this activity malicious? Justify your answer using the source host, the account and the time.", F("root_cause"), ["admin-remote-session", "troubleshooting-commands"]),
                    new("Q4", "Which commands were run?", "ipconfig, nslookup, nltest, whoami, net, ping, systeminfo", ["troubleshooting-commands"]),
                ];
        }
    }

    /// <summary>Gets the misconfigurations the scenario depends on, for the instructor.</summary>
    /// <param name="scenarioId">Scenario identifier.</param>
    /// <returns>Pairs of identifier and description.</returns>
    public static ImmutableArray<(string Id, string Description)> Misconfigurations(string scenarioId) => scenarioId switch
    {
        ScenarioIds.RdpPasswordSpray =>
        [
            ("exposed-rdp", "Remote Desktop (TCP 3389) is forwarded from the Internet to the remote desktop server without a gateway or VPN."),
            ("weak-password-pattern", "Some accounts use a predictable season-and-year password pattern."),
            ("no-source-restriction", "No source address restriction or rate limit protects the exposed service."),
        ],
        ScenarioIds.StaleMobileLockouts =>
        [
            ("stale-mobile-credential", "A mobile device keeps the employee's old password after a password change."),
        ],
        _ => [],
    };
}
