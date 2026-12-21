using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Scenarios;

/// <summary>
/// EC-AT-01 and EC-AT-02. The golden runs satisfy every implemented Phase 1 invariant, and for each invariant a test corrupts one record and
/// requires the validator to report exactly that violation. Invariants not listed here are not implemented (see PROGRESS.md).
/// </summary>
[Trait(TestTraits.Category, TestTraits.Categories.Invariant)]
public sealed class CorrelationInvariantTests
{
    private const string Verbose = "veyra.core/verbose-lab";

    private static readonly SimInstant _start = SimInstant.FromUtc(2026, 3, 2, 6, 0, 0);

    private static readonly string[] _implemented = ["COR-001", "COR-011", "COR-012", "COR-013", "COR-015", "COR-020", "COR-021", "COR-022", "COR-023", "COR-090", "COR-091"];

    private static (RecordingOutput Output, RunSummary Summary) Golden(string scenario, string posture = Verbose, ulong seed = 20260101)
    {
        var output = new RecordingOutput();
        RunSummary summary = RunGenerator.Generate(new RunSpecification(seed, scenario, _start, 7, 20, 1, posture), BuiltInContent.Model, output, TestContext.Current.CancellationToken);
        return (output, summary);
    }

    private static ImmutableArray<CheckResult> Validate(RecordingOutput output, RunSummary summary, Func<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance), (SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)?>? mutate = null)
    {
        var collector = new ValidationCollector(new RecordingOutput(), BuiltInContent.Model);
        foreach (SinkInfo declared in output.Sinks.Values)
        {
            collector.DeclareSink(declared);
        }

        foreach ((SinkInfo sink, SequencedRecord<TelemetryRecord> record, ProvenanceEntry provenance) in output.All)
        {
            (SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)? changed = mutate?.Invoke((sink, record, provenance));
            collector.Write(sink, changed?.Record ?? record, changed?.Provenance ?? provenance);
        }

        return collector.BuildReports(summary).Single(r => r.Name == "correlation").Checks;
    }

    // EC-AT-01: the golden runs pass every implemented invariant with zero errors, in every posture.
    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray, "veyra.core/windows-default")]
    [InlineData(ScenarioIds.RdpPasswordSpray, "veyra.core/baseline-recommended")]
    [InlineData(ScenarioIds.RdpPasswordSpray, Verbose)]
    [InlineData(ScenarioIds.StaleMobileLockouts, "veyra.core/windows-default")]
    [InlineData(ScenarioIds.StaleMobileLockouts, Verbose)]
    [InlineData(ScenarioIds.AdminDiscovery, "veyra.core/windows-default")]
    [InlineData(ScenarioIds.AdminDiscovery, Verbose)]
    public void Golden_Runs_Satisfy_Every_Implemented_Invariant(string scenario, string posture)
    {
        (RecordingOutput output, RunSummary summary) = Golden(scenario, posture);
        ImmutableArray<CheckResult> checks = Validate(output, summary);
        checks.Where(c => !c.Passed).Should().BeEmpty(string.Join("; ", checks.Where(c => !c.Passed).Select(c => c.Id + ": " + c.Detail)));
        checks.Select(c => c.Id).Should().Contain(_implemented);
    }

    // EC-AT-02: each corruption is reported as exactly its own violation and no other.
    [Theory]
    [InlineData("COR-001")]
    [InlineData("COR-011")]
    [InlineData("COR-012")]
    [InlineData("COR-013")]
    [InlineData("COR-015")]
    [InlineData("COR-020")]
    [InlineData("COR-021")]
    [InlineData("COR-022")]
    [InlineData("COR-023")]
    [InlineData("COR-090")]
    [InlineData("COR-091")]
    public void One_Corrupted_Record_Is_Reported_As_Exactly_That_Violation(string invariant)
    {
        (RecordingOutput output, RunSummary summary) = Golden(ScenarioIds.RdpPasswordSpray);
        bool done = false;
        RunSummary mutatedSummary = summary;
        Func<(SinkInfo Sink, SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance), (SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)?>? mutate = null;
        switch (invariant)
        {
            case "COR-001":
                mutate = x => Once(ref done, true, (x.Record, x.Provenance with { Activity = 0 }));
                break;
            case "COR-011":
                mutate = x => Windows(x, ref done, w => w.EventId == 4624, Replace("TargetUserSid", "S-1-5-abc"));
                break;
            case "COR-012":
                mutate = x => Windows(x, ref done, w => w.EventId == 4634, Replace("TargetLogonId", "0xdeadbeef"));
                break;
            case "COR-013":
                mutate = x => Windows(x, ref done, w => w.EventId == 4624 && Value(w, "AuthenticationPackageName") == "Kerberos", Replace("LogonGuid", "{00000000-0000-0000-0000-000000000000}"));
                break;
            case "COR-015":
                mutate = x => Windows(x, ref done, w => w.EventId == 4625, Replace("SubStatus", "0x1"));
                break;
            case "COR-020":
                mutate = x => Windows(x, ref done, w => IsSysmon(w, 1) && Value(w, "ParentImage").EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase), Replace("ParentProcessGuid", "{11111111-2222-3333-4444-555555555555}"));
                break;
            case "COR-021":
                mutate = x => Windows(x, ref done, w => IsSysmon(w, 1) && Value(w, "Image").EndsWith("whoami.exe", StringComparison.OrdinalIgnoreCase), Replace("ProcessId", "5001"));
                break;
            case "COR-022":
                mutate = x => Windows(x, ref done, w => IsSysmon(w, 5), Replace("ProcessGuid", "{99999999-2222-3333-4444-555555555555}"));
                break;
            case "COR-023":
                mutate = x => Windows(x, ref done, w => IsSysmon(w, 1) && Value(w, "Image").EndsWith("whoami.exe", StringComparison.OrdinalIgnoreCase), Replace("Image", @"C:\Windows\System32\Taskmgr.exe"));
                break;
            case "COR-090":
                mutatedSummary = summary with { Scenario = summary.Scenario with { Answers = [.. summary.Scenario.Answers.Select(a => a.Ref == "firstRemoteLogon" ? a with { Records = ["r-ffffff-ffffffffff"] } : a)] } };
                break;
            case "COR-091":
                mutate = x => x.Provenance.Label == CausalLabel.Benign ? Once(ref done, true, (x.Record, x.Provenance with { Label = CausalLabel.Malicious, ScenarioId = null, StepId = null })) : null;
                break;
        }

        ImmutableArray<CheckResult> checks = Validate(output, mutatedSummary, mutate);
        done.Should().Be(invariant is "COR-090" ? false : true, "the corruption must have been applied");
        string[] failed = [.. checks.Where(c => !c.Passed).Select(c => c.Id)];
        failed.Should().Equal([invariant], string.Join("; ", checks.Where(c => !c.Passed).Select(c => c.Id + ": " + c.Detail)));
    }

    [Fact]
    public void The_Lockout_Invariant_Reports_A_Lockout_Without_Enough_Failures()
    {
        (RecordingOutput output, RunSummary summary) = Golden(ScenarioIds.StaleMobileLockouts, "veyra.core/windows-default");
        int removed = 0;
        ImmutableArray<CheckResult> checks = Validate(output, summary, x =>
        {
            // Turn the account-failure records of the first locked account into successes, so that the lockout has no cause.
            if (x.Record.Record is WindowsEventRecord { EventId: 4776 } w && Value(w, "Status") == "0xc000006a" && removed < 10_000)
            {
                removed++;
                return (x.Record with { Record = w with { Data = Replace("Status", "0x0")(w) } }, x.Provenance);
            }

            return null;
        });
        checks.Single(c => c.Id == "COR-015").Passed.Should().BeFalse();
    }

    private static (SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)? Once(ref bool done, bool apply, (SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance) value)
    {
        if (done || !apply)
        {
            return null;
        }

        done = true;
        return value;
    }

    private static (SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance)? Windows(
        (SinkInfo Sink, SequencedRecord<TelemetryRecord> Record, ProvenanceEntry Provenance) x,
        ref bool done,
        Func<WindowsEventRecord, bool> match,
        Func<WindowsEventRecord, ImmutableArray<KeyValuePair<string, string>>> change)
    {
        if (done || x.Record.Record is not WindowsEventRecord w || !match(w))
        {
            return null;
        }

        done = true;
        return (x.Record with { Record = w with { Data = change(w) } }, x.Provenance);
    }

    private static Func<WindowsEventRecord, ImmutableArray<KeyValuePair<string, string>>> Replace(string name, string value)
        => w => [.. w.Data.Select(d => d.Key == name ? new KeyValuePair<string, string>(name, value) : d)];

    private static bool IsSysmon(WindowsEventRecord w, ushort id) => w.Channel == "Microsoft-Windows-Sysmon/Operational" && w.EventId == id;

    private static string Value(WindowsEventRecord w, string name) => w.Data.FirstOrDefault(d => d.Key == name).Value ?? string.Empty;
}
