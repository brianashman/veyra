using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Veyra.Core.Definitions;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;

namespace Veyra.Application.Runs;

/// <summary>
/// The Phase 1 correlation invariants that can be checked from the written records (event correlation §5). The checker streams: it keeps session and process
/// state per host, never the records. Each invariant counts its violations and keeps one example.
/// </summary>
internal sealed partial class CorrelationInvariants
{
    private const int LockoutThreshold = 10;
    private static readonly TimeSpan _lockoutWindow = TimeSpan.FromMinutes(30);
    private static readonly HashSet<string> _baselineParents = new(StringComparer.OrdinalIgnoreCase) { "winlogon.exe", "wininit.exe", "services.exe", "lsass.exe", "smss.exe", "csrss.exe" };
    private static readonly HashSet<(string Status, string SubStatus)> _failurePairs =
    [
        ("0xc000006d", "0xc000006a"),
        ("0xc000006d", "0xc0000064"),
        ("0xc0000234", "0x0"),
    ];

    private readonly ContentModel _model;
    private readonly string _platform;
    private readonly Dictionary<string, SessionState> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> _liveGuids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> _livePids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Count, long LastTicks)> _badPasswords = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Counter> _counters = new(StringComparer.Ordinal);
    private readonly HashSet<(string Scenario, string Step)> _maliciousSteps = [];
    private long _firstTicks = long.MaxValue;

    public CorrelationInvariants(ContentModel model, string platformId)
    {
        _model = model;
        _platform = platformId;
    }

    public void Observe(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
    {
        _firstTicks = Math.Min(_firstTicks, record.Record.Timestamp.UtcTicks);

        // COR-001: every record has a provenance chain to an action and an activity.
        if (provenance.Activity == 0 || provenance.ActionKind.Length == 0)
        {
            Fail("COR-001", "record " + record.Id + " has no provenance chain");
        }

        // COR-091: malicious records trace to a scenario step; benign-suspicious records trace to a scenario or a benign behavior.
        if (provenance.Label == CausalLabel.Malicious)
        {
            if (provenance.ScenarioId is null || provenance.StepId is null)
            {
                Fail("COR-091", "malicious record " + record.Id + " has no scenario step");
            }
            else
            {
                _maliciousSteps.Add((provenance.ScenarioId, provenance.StepId));
            }
        }

        if (record.Record is WindowsEventRecord e)
        {
            ObserveWindows(sink, record, e);
        }
    }

    public ImmutableArray<CheckResult> Results(ScenarioReport scenario)
    {
        // COR-091 second half: the steps that produced malicious records are labeled malicious in the scenario.
        foreach ((string scenarioId, string step) in _maliciousSteps)
        {
            StepReport? report = null;
            foreach (StepReport s in scenario.Steps)
            {
                if (s.Id == step)
                {
                    report = s;
                }
            }

            if (scenarioId != scenario.Id || report is null || report.Label != "Malicious")
            {
                Fail("COR-091", $"malicious records come from step '{step}', which the scenario does not label malicious");
            }
        }

        // COR-090: every expectation and answer-key reference resolves to existing records.
        HashSet<string> observed = [];
        foreach (ExpectationResult e in scenario.Expectations)
        {
            if (e.FirstRecord.Length > 0)
            {
                observed.Add(e.FirstRecord);
                observed.Add(e.LastRecord);
            }

            if (e.Status == ExpectationStatus.Met && e.Count > 0 && e.FirstRecord.Length == 0)
            {
                Fail("COR-090", "expectation " + e.Id + " was met but names no record");
            }
        }

        HashSet<string> refs = [];
        foreach (QuestionReport q in scenario.Questions)
        {
            refs.Add(q.Ref);
        }

        HashSet<string> answered = [];
        foreach (ResolvedAnswer a in scenario.Answers)
        {
            answered.Add(a.Ref);
            if (string.IsNullOrWhiteSpace(a.Value) || a.Value.Contains("{{", StringComparison.Ordinal))
            {
                Fail("COR-090", "answer " + a.Ref + " is empty or unresolved");
            }

            foreach (string id in a.Records)
            {
                if (!observed.Contains(id))
                {
                    Fail("COR-090", "answer " + a.Ref + " names the record " + id + ", which no expectation observed");
                }
            }
        }

        if (!refs.IsSubsetOf(answered))
        {
            Fail("COR-090", "a question has no answer");
        }

        ImmutableArray<CheckResult>.Builder list = ImmutableArray.CreateBuilder<CheckResult>();
        foreach ((string id, string description) in Descriptions)
        {
            Counter c = _counters.GetValueOrDefault(id) ?? new Counter();
            list.Add(new CheckResult(id, description, "error", c.Count == 0, c.Count, c.Example ?? string.Empty));
        }

        return list.ToImmutable();
    }

    internal static IReadOnlyList<(string Id, string Description)> Descriptions { get; } =
    [
        ("COR-001", "Every record has a provenance chain to an action and an activity"),
        ("COR-011", "SIDs are well formed"),
        ("COR-012", "Logon identifiers are unique per host, referenced sessions exist, and logoff comes last"),
        ("COR-013", "Kerberos logons carry a logon GUID; NTLM and local logons carry the all-zero GUID"),
        ("COR-015", "Logon failures carry a valid status and sub-status; lockouts follow the policy's failure count"),
        ("COR-020", "Every process start has a parent that was alive, or a baseline parent"),
        ("COR-021", "Process identifiers are unique among live processes and are multiples of 4"),
        ("COR-022", "Process exit follows a start with the same identity"),
        ("COR-023", "Parent to child pairs are permitted by the platform lineage catalog"),
        ("COR-090", "Every expectation and answer-key reference resolves to existing records"),
        ("COR-091", "Malicious records trace to a malicious scenario step"),
    ];

    private void ObserveWindows(SinkInfo sink, SequencedRecord<TelemetryRecord> record, WindowsEventRecord e)
    {
        string host = e.Computer;
        string id = record.Id.ToString();
        foreach (KeyValuePair<string, string> pair in e.Data)
        {
            if (pair.Key.EndsWith("Sid", StringComparison.Ordinal) && pair.Value is not ("" or "-" or "S-1-0-0") && !Sid().IsMatch(pair.Value))
            {
                Fail("COR-011", $"malformed SID '{pair.Value}' in {id}");
            }
        }

        if (e.Channel == "Security")
        {
            ObserveSecurity(host, record, e, id);
        }
        else if (e.Channel == "System" && e.EventId == 6005)
        {
            // The host booted: sessions and processes of the previous boot are gone.
            _liveGuids.Remove(host);
            _livePids.Remove(host);
            List<string> stale = [];
            foreach (string key in _sessions.Keys)
            {
                if (key.StartsWith(host + "|", StringComparison.Ordinal))
                {
                    stale.Add(key);
                }
            }

            foreach (string key in stale)
            {
                _sessions.Remove(key);
            }
        }
        else if (e.Channel == "Microsoft-Windows-Sysmon/Operational" && e.EventId is 1 or 5)
        {
            ObserveSysmon(host, e, id);
        }

        _ = sink;
    }

    private void ObserveSecurity(string host, SequencedRecord<TelemetryRecord> record, WindowsEventRecord e, string id)
    {
        switch (e.EventId)
        {
            case 4624:
                {
                    string key = host + "|" + Get(e, "TargetLogonId");
                    if (_sessions.TryGetValue(key, out SessionState? existing) && !existing.Closed)
                    {
                        Fail("COR-012", "logon id " + key + " reused while open at " + id);
                    }
                    else if (existing is { Closed: true })
                    {
                        Fail("COR-012", "logon id " + key + " reused after logoff at " + id);
                    }

                    _sessions[key] = new SessionState(record.Record.Timestamp.UtcTicks);
                    string package = Get(e, "AuthenticationPackageName") ?? string.Empty;
                    string guid = Get(e, "LogonGuid") ?? string.Empty;
                    bool zero = guid is "{00000000-0000-0000-0000-000000000000}" or "-";
                    if ((package == "Kerberos" && zero) || (package == "NTLM" && !zero))
                    {
                        Fail("COR-013", $"{package} logon with LogonGuid {guid} at {id}");
                    }

                    break;
                }

            case 4634:
            case 4647:
                {
                    string key = host + "|" + Get(e, "TargetLogonId");
                    if (!_sessions.TryGetValue(key, out SessionState? state) || state.Closed)
                    {
                        Fail("COR-012", "logoff of unknown or closed session " + key + " at " + id);
                    }
                    else if (e.EventId == 4634)
                    {
                        // 4647 (user-initiated logoff) precedes the 4634 that tears the session down; only 4634 closes it.
                        state.Closed = true;
                    }

                    break;
                }

            case 4672:
            case 4688:
                {
                    string key = host + "|" + Get(e, "SubjectLogonId");
                    if (IsWellKnownLuid(Get(e, "SubjectLogonId")))
                    {
                        break;
                    }

                    if (!_sessions.TryGetValue(key, out SessionState? state))
                    {
                        Fail("COR-012", "record references the unknown session " + key + " at " + id);
                    }
                    else if (state.Closed)
                    {
                        Fail("COR-012", "record references the closed session " + key + " at " + id);
                    }

                    if (e.EventId == 4688 && Get(e, "NewProcessId") is { } pid && !HexMultipleOfFour(pid))
                    {
                        Fail("COR-021", "process id " + pid + " is not a multiple of 4 at " + id);
                    }

                    break;
                }

            case 4625:
                {
                    string status = Get(e, "Status") ?? string.Empty;
                    string sub = Get(e, "SubStatus") ?? string.Empty;
                    if (!_failurePairs.Contains((status, sub)))
                    {
                        Fail("COR-015", $"status {status}/{sub} at {id} is not a known failure branch");
                    }

                    break;
                }

            case 4771:
            case 4776:
                ObserveDirectoryFailure(e, record.Record.Timestamp.UtcTicks, id);
                break;
            case 4740:
                {
                    string account = Get(e, "TargetUserName") ?? string.Empty;
                    long now = record.Record.Timestamp.UtcTicks;
                    bool nearStart = now - _firstTicks < _lockoutWindow.Ticks * 2;
                    long count = _badPasswords.TryGetValue(account, out (long Count, long LastTicks) bad) ? bad.Count : 0;
                    if (!nearStart && count < LockoutThreshold)
                    {
                        Fail("COR-015", $"{account} was locked out after {count} bad passwords (policy: {LockoutThreshold}) at {id}");
                    }

                    _badPasswords.Remove(account);
                    break;
                }
        }
    }

    private void ObserveDirectoryFailure(WindowsEventRecord e, long ticks, string id)
    {
        _ = id;
        string account = Get(e, "TargetUserName") ?? string.Empty;
        string status = Get(e, "Status") ?? string.Empty;
        bool failure = (e.EventId == 4776 && status == "0xc000006a") || (e.EventId == 4771 && status == "0x18");
        bool success = (e.EventId == 4776 && status == "0x0") || (e.EventId == 4768 && status == "0x0");
        if (failure)
        {
            (long count, long last) = _badPasswords.TryGetValue(account, out (long Count, long LastTicks) bad) ? bad : (0, 0);
            count = ticks - last > _lockoutWindow.Ticks ? 1 : count + 1;
            _badPasswords[account] = (count, ticks);
        }
        else if (success)
        {
            _badPasswords.Remove(account);
        }
    }

    private void ObserveSysmon(string host, WindowsEventRecord e, string id)
    {
        if (!_liveGuids.TryGetValue(host, out Dictionary<string, string>? guids))
        {
            _liveGuids[host] = guids = new Dictionary<string, string>(StringComparer.Ordinal);
            _livePids[host] = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        Dictionary<string, string> pids = _livePids[host];
        string guid = Get(e, "ProcessGuid") ?? string.Empty;
        string pid = Get(e, "ProcessId") ?? string.Empty;
        if (e.EventId == 5)
        {
            if (!guids.Remove(guid))
            {
                Fail("COR-022", "process exit without a start: " + guid + " at " + id);
            }

            pids.Remove(pid);
            return;
        }

        string parentGuid = Get(e, "ParentProcessGuid") ?? string.Empty;
        string image = Get(e, "Image") ?? string.Empty;
        string parentImage = Get(e, "ParentImage") ?? string.Empty;
        string parentName = parentImage[(parentImage.LastIndexOf('\\') + 1)..];
        if (!guids.ContainsKey(parentGuid) && !_baselineParents.Contains(parentName))
        {
            Fail("COR-020", $"{image} at {id} has a parent ({parentGuid}, {parentImage}) that was not alive");
        }

        if (!int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out int pidNumber) || pidNumber % 4 != 0)
        {
            Fail("COR-021", $"process id {pid} is not a multiple of 4 at {id}");
        }

        if (pids.TryGetValue(pid, out string? other) && guids.ContainsKey(other))
        {
            Fail("COR-021", $"process id {pid} is already live on {host} at {id}");
        }

        if (!_model.AllowsLineage(_platform, parentImage, image) && !_baselineParents.Contains(parentName))
        {
            Fail("COR-023", $"{parentImage} -> {image} is not in the lineage catalog at {id}");
        }

        guids[guid] = image;
        pids[pid] = guid;
    }

    private static bool IsWellKnownLuid(string? luid) => luid is "0x3e7" or "0x3e4" or "0x3e5" or "0x0" or null;

    private static bool HexMultipleOfFour(string hex)
        => hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && long.TryParse(hex.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long value) && value % 4 == 0;

    private static string? Get(WindowsEventRecord e, string name)
    {
        foreach (KeyValuePair<string, string> pair in e.Data)
        {
            if (pair.Key == name)
            {
                return pair.Value;
            }
        }

        return null;
    }

    private void Fail(string check, string example)
    {
        if (!_counters.TryGetValue(check, out Counter? counter))
        {
            _counters[check] = counter = new Counter();
        }

        counter.Count++;
        counter.Example ??= example;
    }

    [GeneratedRegex(@"^S-1-\d{1,2}(-\d{1,10}){1,15}$")]
    private static partial Regex Sid();

    private sealed class SessionState
    {
        public SessionState(long openedTicks) => OpenedTicks = openedTicks;

        public long OpenedTicks { get; }

        public bool Closed { get; set; }
    }

    private sealed class Counter
    {
        public long Count { get; set; }

        public string? Example { get; set; }
    }
}
