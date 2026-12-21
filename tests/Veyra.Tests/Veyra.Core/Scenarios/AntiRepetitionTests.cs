using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Telemetry;
using Veyra.Core.World;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Scenarios;

/// <summary>
/// CP-AT-06 / M03-AT-3: anti-repetition metrics of content packs spec §8.1 on generated runs. AR-2 to AR-5 measure generated documents, email and
/// text families; Phase 1 generates none (they arrive with M04 in Phase 3), so only the metrics that apply to Phase 1 artifacts are asserted here.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Categories.Realism)]
public sealed partial class AntiRepetitionTests
{
    private static readonly SimInstant _start = SimInstant.FromUtc(2026, 3, 2, 6, 0, 0);

    private static RecordingOutput Run(string scenario, ulong seed = 11, int employees = 30)
    {
        var output = new RecordingOutput();
        RunGenerator.Generate(new RunSpecification(seed, scenario, _start, 7, employees, 1), BuiltInContent.Model, output, TestContext.Current.CancellationToken);
        return output;
    }

    // AR-1: duplicate full names in one organization stay at zero (the generator draws names until the account name is unique).
    [Fact]
    public void AR1_No_Duplicate_Full_Names_In_Any_Organization()
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            WorldModel world = global::Veyra.Core.Environment.SmallBusinessGenerator.Generate(seed, 60, BuiltInContent.Model.Parts, RunSpecification.BlueprintContentId, _start);
            world.Accounts.Select(a => a.DisplayName).Should().OnlyHaveUniqueItems($"seed {seed}");
        }
    }

    // AR-3 (the part that applies in Phase 1): the share of distinct values among the DNS names employees look up is high within one workstation-day.
    [Fact]
    public void AR3_Browsing_Uses_Many_Distinct_Destinations()
    {
        RecordingOutput output = Run(ScenarioIds.StaleMobileLockouts);
        Dictionary<(string Host, DateOnly Day), List<string>> perWorkstationDay = [];
        foreach ((SinkInfo _, SequencedRecord<TelemetryRecord> record, ProvenanceEntry _) in output.All)
        {
            if (record.Record is ZeekDnsRecord { QTypeName: "A" } dns && dns.OrigHost.StartsWith("10.20.1", StringComparison.Ordinal) && dns.Query.EndsWith(".example", StringComparison.Ordinal))
            {
                (string, DateOnly) key = (dns.OrigHost, DateOnly.FromDateTime(dns.Timestamp.ToDateTimeUtc()));
                if (!perWorkstationDay.TryGetValue(key, out List<string>? list))
                {
                    perWorkstationDay[key] = list = [];
                }

                list.Add(dns.Query);
            }
        }

        List<double> ratios = [.. perWorkstationDay.Values.Where(v => v.Count >= 20).Select(v => (double)v.Distinct().Count() / v.Count)];
        ratios.Should().NotBeEmpty();
        ratios.Average().Should().BeGreaterThan(0.35, "browsing must not repeat the same few sites; the pool has 40 destinations");
        output.All.Select(r => r.Record.Record).OfType<ZeekDnsRecord>().Select(d => d.Query).Distinct().Count().Should().BeGreaterThan(30);
    }

    // AR-6: more than three identical consecutive commands in a session are flagged unless a behavior explains them.
    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    public void AR6_No_Session_Repeats_The_Same_Command_More_Than_Three_Times_In_A_Row(string scenario)
    {
        RecordingOutput output = Run(scenario);
        foreach (IGrouping<string, string> session in output.All
            .Select(r => r.Record.Record)
            .OfType<WindowsEventRecord>()
            .Where(e => e is { Channel: "Microsoft-Windows-Sysmon/Operational", EventId: 1 })
            .GroupBy(e => e.Computer + "|" + e.Data.First(d => d.Key == "LogonId").Value, e => e.Data.First(d => d.Key == "CommandLine").Value))
        {
            int run = 1;
            string? previous = null;
            foreach (string command in session)
            {
                run = command == previous ? run + 1 : 1;
                run.Should().BeLessThanOrEqualTo(3, $"{session.Key}: {command}");
                previous = command;
            }
        }
    }

    // AR-7: inter-event intervals of human-driven activity are not machine-regular (coefficient of variation >= 0.3).
    [Fact]
    public void AR7_Human_Driven_Intervals_Have_A_Coefficient_Of_Variation_Of_At_Least_0_3()
    {
        RecordingOutput output = Run(ScenarioIds.AdminDiscovery, employees: 40);
        List<double> gaps = [];
        foreach (IGrouping<string, SimInstant> session in output.All
            .Select(r => r.Record.Record)
            .OfType<WindowsEventRecord>()
            .Where(e => e is { Channel: "Microsoft-Windows-Sysmon/Operational", EventId: 1 } && e.Data.Any(d => d is { Key: "Image", Value: var image } && image.Contains("System32", StringComparison.Ordinal) && !image.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase) && !image.EndsWith("userinit.exe", StringComparison.OrdinalIgnoreCase) && !image.EndsWith("winlogon.exe", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(e => e.Computer, e => e.Timestamp))
        {
            List<SimInstant> times = [.. session.Order()];
            for (int i = 1; i < times.Count; i++)
            {
                double gap = (times[i] - times[i - 1]).TotalSeconds;
                if (gap < 600)
                {
                    gaps.Add(gap);
                }
            }
        }

        gaps.Count.Should().BeGreaterThan(5);
        Cv(gaps).Should().BeGreaterThanOrEqualTo(0.3);

        // Employee web browsing: gaps between lookups of one workstation.
        List<double> browseGaps = [];
        foreach (IGrouping<string, SimInstant> host in output.All.Select(r => r.Record.Record).OfType<ZeekDnsRecord>().Where(d => d.Query.EndsWith(".example", StringComparison.Ordinal) && d.QTypeName == "A").GroupBy(d => d.OrigHost, d => d.Timestamp))
        {
            List<SimInstant> times = [.. host.Order()];
            browseGaps.AddRange(Enumerable.Range(1, times.Count - 1).Select(i => (times[i] - times[i - 1]).TotalSeconds).Where(g => g < 3600));
        }

        Cv(browseGaps).Should().BeGreaterThanOrEqualTo(0.3);
    }

    // AR-8: banned placeholder vocabulary never appears in generated artifacts (VY2400).
    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.StaleMobileLockouts)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    public void AR8_Generated_Artifacts_Contain_No_Placeholder_Vocabulary(string scenario)
    {
        Regex banned = Placeholders();
        RecordingOutput output = Run(scenario);
        int scanned = 0;
        foreach ((SinkInfo _, SequencedRecord<TelemetryRecord> record, ProvenanceEntry _) in output.All)
        {
            string text = record.Record switch
            {
                WindowsEventRecord w => string.Join(' ', w.Data.Select(d => d.Value)),
                ZeekDnsRecord z => z.Query + " " + z.OrigHost,
                FirewallLogRecord f => f.SourceIp + " " + f.DestinationIp,
                _ => string.Empty,
            };
            banned.IsMatch(text).Should().BeFalse(text);
            scanned++;
        }

        scanned.Should().BeGreaterThan(10_000);
    }

    private static double Cv(List<double> values)
    {
        double mean = values.Average();
        double variance = values.Sum(v => (v - mean) * (v - mean)) / values.Count;
        return Math.Sqrt(variance) / mean;
    }

    [GeneratedRegex(@"\b(lorem ipsum|john doe|jane doe|foo|bar|test123|asdf|acme|example corp|todo)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholders();
}
