using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Core.Definitions;
using Veyra.Core.Environment;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Simulation;
using Veyra.Core.Time;
using Veyra.Core.Telemetry;
using Veyra.Core.World;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Scenarios;

[Trait(TestTraits.Category, TestTraits.Categories.Invariant)]
public sealed class WorldAndPostureTests
{
    private static readonly SimInstant _start = SimInstant.FromUtc(2026, 3, 2, 6, 0, 0);

    private static RecordingOutput Run(string scenario, string posture, int employees = 12, int days = 7, SimInstant? start = null, ulong seed = 3)
    {
        var output = new RecordingOutput();
        RunGenerator.Generate(new RunSpecification(seed, scenario, start ?? _start, days, employees, 1, posture, AllowProjectedVersions: true), BuiltInContent.Model, output);
        return output;
    }

    // M03-AT-1 subset (DM invariants of the Phase 1 blueprint) over 100 seeds and the size bands.
    [Theory]
    [InlineData(8)]
    [InlineData(25)]
    [InlineData(60)]
    public void Generated_Worlds_Satisfy_The_Blueprint_Invariants_For_Many_Seeds(int employees)
    {
        ContentModelParts parts = BuiltInContent.Model.Parts;
        for (ulong seed = 1; seed <= 100; seed++)
        {
            WorldModel world = SmallBusinessGenerator.Generate(seed, employees, parts, RunSpecification.BlueprintContentId, _start);
            world.Hosts.Select(h => h.Name).Should().OnlyHaveUniqueItems();
            world.Hosts.Select(h => h.IpAddress).Should().OnlyHaveUniqueItems();
            world.Accounts.Select(a => a.SamAccountName).Should().OnlyHaveUniqueItems();
            world.Accounts.Select(a => a.Sid).Should().OnlyHaveUniqueItems();
            world.Accounts.Should().HaveCount(employees);
            world.Hosts.Count(h => h.Role == HostRole.Workstation).Should().Be(employees);
            world.Accounts.Count(a => a.Password == PasswordPattern.SeasonYear).Should().BeGreaterThan(0);
            world.Accounts.Count(a => a.HasStaleMobileDevice).Should().Be(1);
            world.Accounts.Single(a => a.HasStaleMobileDevice).Password.Should().NotBe(PasswordPattern.SeasonYear);
            world.Accounts[0].IsAdministrator.Should().BeTrue();
            world.Hosts.Should().OnlyContain(h => h.IpAddress.StartsWith("10.20.", StringComparison.Ordinal));
            world.AdversaryAddresses.Should().OnlyContain(a => a.StartsWith("198.51.100.", StringComparison.Ordinal));
        }
    }

    // CP-AT-07: no host runs a build that was released after the host was installed.
    [Fact]
    public void Every_Host_Runs_A_Build_Released_Before_Its_Install_Date()
    {
        ContentModelParts parts = BuiltInContent.Model.Parts;
        List<OsBuildEntry> all = [.. parts.OsCatalogs.Values.SelectMany(c => c.Entries)];
        for (ulong seed = 1; seed <= 100; seed++)
        {
            WorldModel world = SmallBusinessGenerator.Generate(seed, 30, parts, RunSpecification.BlueprintContentId, _start);
            foreach (WorldHost host in world.Hosts.Where(h => h.Role is HostRole.Workstation or HostRole.DomainController or HostRole.RemoteDesktopHost))
            {
                string build = host.OsBuild[5..];
                OsBuildEntry entry = all.First(e => e.Build.ToString(System.Globalization.CultureInfo.InvariantCulture) == build && host.OsProduct.StartsWith(e.Product, StringComparison.Ordinal));
                entry.ReleasedOn.Should().BeOnOrBefore(host.InstallDate, host.Name);
                host.InstallDate.Should().BeOnOrBefore(DateOnly.FromDateTime(_start.ToDateTimeUtc()));
            }
        }
    }

    [Fact]
    public void Sensor_Postures_Deploy_Sources_Where_They_Declare()
    {
        RecordingOutput basic = Run(ScenarioIds.RdpPasswordSpray, "veyra.core/windows-default");
        RecordingOutput baseline = Run(ScenarioIds.RdpPasswordSpray, "veyra.core/baseline-recommended");
        RecordingOutput verbose = Run(ScenarioIds.RdpPasswordSpray, "veyra.core/verbose-lab");

        basic.Sinks.Values.Where(s => s.Source == SourceIds.WindowsSysmon).Should().BeEmpty();
        baseline.Sinks.Values.Where(s => s.Source == SourceIds.WindowsSysmon).Select(s => s.Host).Should().HaveCount(2).And.OnlyContain(h => h.Contains("DC", StringComparison.Ordinal) || h.Contains("RDS", StringComparison.Ordinal));
        verbose.Sinks.Values.Count(s => s.Source == SourceIds.WindowsSysmon).Should().Be(2 + 12);

        // 4688 (process creation) only with the recommended baseline and the verbose laboratory.
        int Count(RecordingOutput o, int id) => o.All.Count(r => r.Record.Record is WindowsEventRecord w && w.EventId == id && w.Channel == "Security");
        Count(basic, 4688).Should().Be(0);
        Count(baseline, 4688).Should().BeGreaterThan(0);
        Count(verbose, 4688).Should().BeGreaterThanOrEqualTo(Count(baseline, 4688));

        // The domain controller validates credentials (4776) in every posture, because its default audit policy includes it.
        Count(basic, 4776).Should().BeGreaterThan(20);
        Count(baseline, 4776).Should().BeGreaterThan(20);
    }

    [Fact]
    public void Unknown_Posture_Is_Rejected()
    {
        Action act = () => Run(ScenarioIds.RdpPasswordSpray, "veyra.core/nope");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Holidays_Remove_Employee_Logons_For_The_Day()
    {
        // 2026-12-25 is Christmas Day (a Friday); 2026-12-24 is an ordinary Thursday.
        var start = SimInstant.FromUtc(2026, 12, 24, 6, 0, 0);
        RecordingOutput output = Run(ScenarioIds.StaleMobileLockouts, "veyra.core/baseline-recommended", employees: 20, days: 2, start: start);
        TimeZoneRules zone = RunGenerator.HeadquartersTimeZone(BuiltInContent.Model);
        List<DateOnly> logonDays = [.. output.All
            .Where(r => r.Record.Record is WindowsEventRecord { EventId: 4624, Channel: "Security" } w && w.Data.Any(d => d.Key == "LogonType" && d.Value == "2"))
            .Select(r => zone.ToLocal(r.Record.Record.Timestamp).Date)];
        logonDays.Count(d => d == new DateOnly(2026, 12, 24)).Should().BeGreaterThan(10);
        logonDays.Count(d => d == new DateOnly(2026, 12, 25)).Should().Be(0);
    }

    // Platform lineage rules (platform profile) hold for every process creation.
    [Fact]
    public void Process_Creations_Follow_The_Platform_Lineage_Rules()
    {
        ContentModelParts parts = BuiltInContent.Model.Parts;
        PlatformProfile platform = parts.PlatformProfiles["veyra.core/windows"];
        var keyByPath = platform.Images.ToDictionary(i => i.Path, i => i.Key, StringComparer.OrdinalIgnoreCase);
        RecordingOutput output = Run(ScenarioIds.AdminDiscovery, "veyra.core/verbose-lab", employees: 12, days: 2);
        int checkedCount = 0;
        foreach ((SinkInfo _, SequencedRecord<TelemetryRecord> record, ProvenanceEntry _) in output.All)
        {
            if (record.Record is WindowsEventRecord { Channel: "Microsoft-Windows-Sysmon/Operational", EventId: 1 } e)
            {
                string image = e.Data.First(d => d.Key == "Image").Value;
                string parent = e.Data.First(d => d.Key == "ParentImage").Value;
                keyByPath.Should().ContainKey(image);
                keyByPath.Should().ContainKey(parent);
                platform.Lineage.Any(rule => rule.Parent == keyByPath[parent] && rule.Children.Contains(keyByPath[image])).Should().BeTrue($"{keyByPath[parent]} -> {keyByPath[image]}");
                checkedCount++;
            }
        }

        checkedCount.Should().BeGreaterThan(50);
    }
}
