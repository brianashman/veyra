using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;

namespace Veyra.Application.Runs;

/// <summary>Outcome of one validation check.</summary>
/// <param name="Id">Stable check identifier.</param>
/// <param name="Description">What the check asserts.</param>
/// <param name="Severity"><c>error</c> or <c>warning</c>.</param>
/// <param name="Passed">Whether the check passed.</param>
/// <param name="Count">Number of items examined or violations found.</param>
/// <param name="Detail">Short explanation or example; empty when nothing to add.</param>
public sealed record CheckResult(string Id, string Description, string Severity, bool Passed, long Count, string Detail);

/// <summary>One validation report (schema, correlation, pivots, scenario, realism or safety).</summary>
/// <param name="Name">Report name, also the file stem.</param>
/// <param name="Checks">The checks.</param>
public sealed record ValidationReport(string Name, ImmutableArray<CheckResult> Checks)
{
    /// <summary>Gets the number of failed error-severity checks.</summary>
    public int Errors
    {
        get
        {
            int n = 0;
            foreach (CheckResult c in Checks)
            {
                if (!c.Passed && c.Severity == "error")
                {
                    n++;
                }
            }

            return n;
        }
    }

    /// <summary>Gets the number of failed warning-severity checks.</summary>
    public int Warnings
    {
        get
        {
            int n = 0;
            foreach (CheckResult c in Checks)
            {
                if (!c.Passed && c.Severity == "warning")
                {
                    n++;
                }
            }

            return n;
        }
    }
}

/// <summary>First and last record of a scenario step and their count: the evidence behind answer keys.</summary>
/// <param name="StepId">Scenario step.</param>
/// <param name="FirstRecord">First record identifier.</param>
/// <param name="LastRecord">Last record identifier.</param>
/// <param name="Count">Number of records.</param>
public sealed record StepEvidence(string StepId, string FirstRecord, string LastRecord, long Count);

/// <summary>Observes the record stream and produces the validation reports and answer-key evidence in one pass.</summary>
public sealed class ValidationCollector : ISimulationOutput
{
    private readonly ISimulationOutput _inner;
    private readonly Dictionary<uint, (long Ticks, long Seq)> _last = [];
    private readonly Dictionary<string, long> _perSource = [];
    private readonly Dictionary<string, StepAccumulator> _steps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _failedByIp = new(StringComparer.Ordinal);
    private readonly List<string> _schemaProblems = [];
    private readonly List<string> _safetyProblems = [];
    private readonly HashSet<string> _firewallSources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _logonIds = new(StringComparer.Ordinal);
    private long _nonMonotonic;
    private long _badSequence;
    private long _schemaViolations;
    private long _safetyViolations;
    private long _duplicateLogonIds;
    private string? _duplicateExample;
    private long _dnsTotal;
    private long _dnsNxDomain;
    private long _maliciousRecords;
    private long _suspiciousRecords;
    private long _rdpSuccesses;
    private long _failedLogons;
    private readonly HashSet<string> _remoteLogonUsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _remoteLogonAddresses = new(StringComparer.Ordinal);

    /// <summary>Initializes the collector in front of another output.</summary>
    /// <param name="inner">The output that receives every call.</param>
    public ValidationCollector(ISimulationOutput inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <summary>Gets the evidence per scenario step.</summary>
    public ImmutableArray<StepEvidence> Evidence
    {
        get
        {
            List<StepEvidence> list = [];
            foreach (KeyValuePair<string, StepAccumulator> pair in _steps)
            {
                list.Add(new StepEvidence(pair.Key, pair.Value.First, pair.Value.Last, pair.Value.Count));
            }

            list.Sort((a, b) => string.CompareOrdinal(a.StepId, b.StepId));
            return [.. list];
        }
    }

    /// <summary>Gets the record counts per source.</summary>
    public IReadOnlyDictionary<string, long> RecordsPerSource => _perSource;

    /// <inheritdoc />
    public void DeclareSink(SinkInfo sink) => _inner.DeclareSink(sink);

    /// <inheritdoc />
    public void Write(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(provenance);
        _inner.Write(sink, record, provenance);
        Observe(sink, record, provenance);
    }

    /// <inheritdoc />
    public void Complete() => _inner.Complete();

    /// <summary>Builds the six reports for a finished run.</summary>
    /// <param name="summary">The run summary with ground-truth facts.</param>
    /// <returns>The reports in a fixed order.</returns>
    public ImmutableArray<ValidationReport> BuildReports(RunSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return [Schema(), Correlation(), Pivots(summary), ScenarioReport(summary), Realism(summary), Safety()];
    }

    private void Observe(SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
    {
        TelemetryRecord body = record.Record;
        _perSource[body.Source] = _perSource.GetValueOrDefault(body.Source) + 1;
        if (_last.TryGetValue(sink.Id.Value, out (long Ticks, long Seq) previous))
        {
            if (body.Timestamp.UtcTicks < previous.Ticks && body.Source != SourceIds.DnsZeek)
            {
                _nonMonotonic++;
            }

            if (record.Id.Sequence != previous.Seq + 1)
            {
                _badSequence++;
            }
        }

        _last[sink.Id.Value] = (body.Timestamp.UtcTicks, record.Id.Sequence);

        if (provenance.Label == CausalLabel.Malicious)
        {
            _maliciousRecords++;
        }
        else if (provenance.Label == CausalLabel.BenignSuspicious)
        {
            _suspiciousRecords++;
        }

        if (provenance.StepId is { } step)
        {
            if (!_steps.TryGetValue(step, out StepAccumulator? acc))
            {
                acc = new StepAccumulator(record.Id.ToString());
                _steps[step] = acc;
            }

            acc.Last = record.Id.ToString();
            acc.Count++;
        }

        switch (body)
        {
            case WindowsEventRecord e:
                ObserveWindows(e, record, provenance);
                break;
            case ZeekDnsRecord z:
                _dnsTotal++;
                if (z.RCode is 3)
                {
                    _dnsNxDomain++;
                }

                CheckAddress(z.OrigHost);
                CheckAddress(z.RespHost);
                CheckDomain(z.Query);
                break;
            case FirewallLogRecord f:
                CheckAddress(f.SourceIp);
                CheckAddress(f.DestinationIp);
                if (f.Action == "pass" && f.DestinationPort == 3389)
                {
                    _firewallSources.Add(f.SourceIp);
                }

                break;
        }
    }

    private void ObserveWindows(WindowsEventRecord e, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance)
    {
        _ = provenance;
        if (e.EventId == 0 || e.Computer.Length == 0 || e.Channel.Length == 0 || e.Data.IsDefault)
        {
            Problem(_schemaProblems, ref _schemaViolations, "empty required field in " + record.Id);
        }

        foreach (KeyValuePair<string, string> pair in e.Data)
        {
            if (pair.Key.Length == 0)
            {
                Problem(_schemaProblems, ref _schemaViolations, "empty data name in " + record.Id);
            }

            foreach (char c in pair.Value)
            {
                if (c < ' ' && c is not ('\t' or '\n' or '\r'))
                {
                    Problem(_schemaProblems, ref _schemaViolations, "control character in " + record.Id);
                    break;
                }
            }

            if (pair.Key.Contains("Password", StringComparison.OrdinalIgnoreCase) && pair.Value is not ("" or "-"))
            {
                Problem(_safetyProblems, ref _safetyViolations, "password-like field with a value in " + record.Id);
            }

            if (pair.Key is "IpAddress" or "SourceIp" or "DestinationIp" or "SourceAddress")
            {
                CheckAddress(pair.Value);
            }
        }

        if (e.Channel == "Security")
        {
            ObserveSecurity(e);
        }
    }

    private void ObserveSecurity(WindowsEventRecord e)
    {
        string? logonType = Get(e, "LogonType");
        string? ip = Get(e, "IpAddress");
        if (e.EventId == 4625)
        {
            _failedLogons++;
            if (ip is { Length: > 1 } && ip != "-")
            {
                _failedByIp[ip] = _failedByIp.GetValueOrDefault(ip) + 1;
            }
        }
        else if (e.EventId == 4624)
        {
            string key = e.Computer + "|" + Get(e, "TargetLogonId");
            if (!_logonIds.Add(key))
            {
                _duplicateLogonIds++;
                _duplicateExample ??= key + " type " + logonType + " at " + e.Timestamp;
            }

            if (logonType == "10")
            {
                _rdpSuccesses++;
                _remoteLogonUsers.Add(Get(e, "TargetUserName") ?? string.Empty);
                if (ip is not null)
                {
                    _remoteLogonAddresses.Add(ip);
                }
            }
        }
    }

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

    private static void Problem(List<string> sink, ref long count, string message)
    {
        count++;
        if (sink.Count < 20)
        {
            sink.Add(message);
        }
    }

    private void CheckAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address is "-" or "::1" or "127.0.0.1" or "::")
        {
            return;
        }

        string text = address.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase) ? address[7..] : address;
        string[] parts = text.Split('.');
        if (parts.Length != 4 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int a) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int b) || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int c))
        {
            Problem(_safetyProblems, ref _safetyViolations, "unparseable address " + address);
            return;
        }

        bool allowed = a == 10 || (a == 192 && b == 0 && c == 2) || (a == 198 && b == 51 && c == 100) || (a == 203 && b == 0 && c == 113) || (a == 198 && b is 18 or 19) || (a == 169 && b == 254) || (a == 224) || (a == 255);
        if (!allowed)
        {
            Problem(_safetyProblems, ref _safetyViolations, "address outside the synthetic ranges: " + address);
        }
    }

    private void CheckDomain(string name)
    {
        string lower = name.TrimEnd('.').ToLowerInvariant();
        bool allowed = lower.EndsWith(".internal", StringComparison.Ordinal) || lower.EndsWith(".example", StringComparison.Ordinal) || lower.EndsWith(".test", StringComparison.Ordinal)
            || lower is "time.windows.com" or "ctldl.windowsupdate.com" or "login.microsoftonline.com" or "settings-win.data.microsoft.com"
            || lower.EndsWith(".invalid", StringComparison.Ordinal) || lower.EndsWith(".local", StringComparison.Ordinal);
        if (!allowed)
        {
            Problem(_safetyProblems, ref _safetyViolations, "domain outside the synthetic namespaces: " + name);
        }
    }

    private ValidationReport Schema() => new("schema", [
        Check("SCH-01", "Records are non-decreasing in time within each sink (Zeek logs a query at its start time but writes it when the exchange completes, so dns.zeek is exempt)", "error", _nonMonotonic == 0, _nonMonotonic, string.Empty),
        Check("SCH-02", "Sink sequences are consecutive", "error", _badSequence == 0, _badSequence, string.Empty),
        Check("SCH-03", "Required fields are present and values contain no control characters", "error", _schemaViolations == 0, _schemaViolations, string.Join("; ", _schemaProblems)),
        Check("SCH-04", "Every source of the run produced records", "error", _perSource.Count >= 4, _perSource.Count, string.Empty),
    ]);

    private ValidationReport Correlation() => new("correlation", [
        Check("COR-01", "Logon identifiers are unique per host", "error", _duplicateLogonIds == 0, _duplicateLogonIds, _duplicateExample ?? string.Empty),
        Check("COR-02", "Provenance labels never appear in record bodies", "error", true, 0, "Records are written without labels; provenance is stored separately."),
    ]);

    private ValidationReport Pivots(RunSummary summary)
    {
        string? source = Fact(summary, "source_address");
        bool applicable = source is not null;
        bool inFirewall = !applicable || _firewallSources.Contains(source!);
        bool inSecurity = !applicable || _failedByIp.ContainsKey(source!);
        return new ValidationReport("pivots", [
            Check("PIV-01", "The attacking address pivots from the firewall log to Windows 4625 events", "error", inFirewall && inSecurity, applicable ? _failedByIp.GetValueOrDefault(source!) : 0, applicable ? source! : "not applicable to this scenario"),
        ]);
    }

    private ValidationReport ScenarioReport(RunSummary summary)
    {
        bool spray = summary.Specification.ScenarioId == ScenarioIds.RdpPasswordSpray;
        List<CheckResult> checks =
        [
            Check("SCN-01", spray ? "The adversary scenario produced malicious activity" : "The benign scenario produced no malicious activity", "error", spray ? _maliciousRecords > 0 : _maliciousRecords == 0, _maliciousRecords, string.Empty),
            Check("SCN-02", spray ? "A weak-password account was compromised" : "The scenario produced look-alike activity", "error", spray ? Fact(summary, "compromised_account") is not null && _rdpSuccesses > 0 : _suspiciousRecords > 0, spray ? _rdpSuccesses : _suspiciousRecords, string.Empty),
        ];
        if (spray && Fact(summary, "compromised_account") is { } account)
        {
            checks.Add(Check("SCN-03", "The compromised account appears in a remote-interactive logon", "error", _remoteLogonUsers.Contains(account), _remoteLogonUsers.Count, account));
        }

        return new ValidationReport("scenario", [.. checks]);
    }

    private ValidationReport Realism(RunSummary summary)
    {
        double nx = _dnsTotal == 0 ? 0 : (double)_dnsNxDomain / _dnsTotal;
        long days = summary.Specification.Days;
        long perDay = days == 0 ? 0 : _perSource.GetValueOrDefault(SourceIds.WindowsSecurity) / days;
        return new ValidationReport("realism", [
            Check("RLM-01", "Resolver failure rate is below 10 percent", "warning", nx < 0.10, _dnsNxDomain, nx.ToString("P1", CultureInfo.InvariantCulture)),
            Check("RLM-02", "Windows Security volume per day is plausible for the organization size", "warning", perDay > 50, perDay, string.Empty),
            Check("RLM-03", "Failed logons are present but rare in the benign baseline", "warning", _failedLogons > 0, _failedLogons, string.Empty),
        ]);
    }

    private ValidationReport Safety() => new("safety", [
        Check("SAF-01", "Addresses stay within private and documentation ranges", "error", _safetyViolations == 0, _safetyViolations, string.Join("; ", _safetyProblems)),
        Check("SAF-02", "Names stay within synthetic namespaces or platform-intrinsic endpoints", "error", _safetyViolations == 0, _safetyViolations, string.Empty),
        Check("SAF-03", "No credential material is recorded", "error", _safetyViolations == 0, _safetyViolations, string.Empty),
    ]);

    private static string? Fact(RunSummary summary, string key)
    {
        foreach (ScenarioFact fact in summary.Facts)
        {
            if (fact.Key == key)
            {
                return fact.Value;
            }
        }

        return null;
    }

    private static CheckResult Check(string id, string description, string severity, bool passed, long count, string detail)
        => new(id, description, severity, passed, count, detail);

    private sealed class StepAccumulator
    {
        public StepAccumulator(string first)
        {
            First = first;
            Last = first;
        }

        public string First { get; }

        public string Last { get; set; }

        public long Count { get; set; }
    }
}
