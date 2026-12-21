using System;
using System.Collections.Immutable;
using AwesomeAssertions;
using NodaTime;
using NodaTime.TimeZones;
using Veyra.Core.Primitives;
using Veyra.Core.Time;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class TimeZoneRulesOracleTests
{
    public static TheoryData<string, TimeZoneRuleSegment[]> Phase1Zones => new()
    {
        { "UTC", [new TimeZoneRuleSegment(DateOnly.MinValue, "UTC0")] },
        { "America/New_York", [new TimeZoneRuleSegment(DateOnly.MinValue, "EST5EDT,M3.2.0,M11.1.0")] },
        { "America/Chicago", [new TimeZoneRuleSegment(DateOnly.MinValue, "CST6CDT,M3.2.0,M11.1.0")] },
        { "America/Denver", [new TimeZoneRuleSegment(DateOnly.MinValue, "MST7MDT,M3.2.0,M11.1.0")] },
        { "America/Los_Angeles", [new TimeZoneRuleSegment(DateOnly.MinValue, "PST8PDT,M3.2.0,M11.1.0")] },
        { "America/Phoenix", [new TimeZoneRuleSegment(DateOnly.MinValue, "MST7")] },
        { "Europe/London", [new TimeZoneRuleSegment(DateOnly.MinValue, "GMT0BST,M3.5.0/1,M10.5.0")] },
        { "Europe/Berlin", [new TimeZoneRuleSegment(DateOnly.MinValue, "CET-1CEST,M3.5.0,M10.5.0/3")] },
        { "Asia/Tokyo", [new TimeZoneRuleSegment(DateOnly.MinValue, "JST-9")] },
        // Australia/Sydney switched end-of-DST from last Sunday of March (2007) to first Sunday of April (2008+).
        {
            "Australia/Sydney",
            [
                new TimeZoneRuleSegment(DateOnly.MinValue, "AEST-10AEDT,M10.5.0,M3.5.0/3"),
                new TimeZoneRuleSegment(new DateOnly(2008, 1, 1), "AEST-10AEDT,M10.1.0,M4.1.0/3"),
            ]
        },
    };

    [Theory]
    [MemberData(nameof(Phase1Zones))]
    public void Transitions_And_Offsets_2007_To_2040_Match_NodaTime_Oracle(string ianaId, TimeZoneRuleSegment[] segments)
    {
        DateTimeZone nodaZone = DateTimeZoneProviders.Tzdb[ianaId];
        var veyraZone = new TimeZoneRules(new TimeZoneId(ianaId), [.. segments]);

        var start = SimInstant.FromUtc(2007, 1, 1, 0, 0, 0);
        var end = SimInstant.FromUtc(2041, 1, 1, 0, 0, 0);

        var nodaStart = Instant.FromUtc(2007, 1, 1, 0, 0);
        var nodaEnd = Instant.FromUtc(2041, 1, 1, 0, 0);

        // Verify start offset matches.
        veyraZone.GetUtcOffset(start).Should().Be(nodaZone.GetUtcOffset(nodaStart).ToTimeSpan(),
            because: $"initial offset for {ianaId} at {start} must match NodaTime");

        // Compare every transition in [2007-01-01, 2041-01-01).
        ImmutableArray<TimeZoneTransition> veyraTransitions = veyraZone.GetTransitions(start, end);
        ZoneInterval[] nodaIntervals = [.. nodaZone.GetZoneIntervals(nodaStart, nodaEnd)];

        // Note: first interval starts before or at 2007-01-01; subsequent intervals correspond to transitions.
        int expectedCount = nodaIntervals.Length - 1;
        veyraTransitions.Length.Should().Be(expectedCount,
            because: $"transition count for {ianaId} in 2007..2040 must match NodaTime TZDB");

        for (int i = 0; i < expectedCount; i++)
        {
            ZoneInterval before = nodaIntervals[i];
            ZoneInterval after = nodaIntervals[i + 1];
            TimeZoneTransition actual = veyraTransitions[i];

            var expectedInstant = SimInstant.FromDateTimeUtc(after.Start.ToDateTimeUtc());
            actual.Instant.Should().Be(expectedInstant, because: $"{ianaId} transition #{i}");
            actual.OffsetBefore.Should().Be(before.WallOffset.ToTimeSpan(), because: $"{ianaId} offset before transition #{i}");
            actual.OffsetAfter.Should().Be(after.WallOffset.ToTimeSpan(), because: $"{ianaId} offset after transition #{i}");
            actual.IsDaylightSavingTime.Should().Be(after.Savings != Offset.Zero, because: $"{ianaId} DST flag transition #{i}");
            actual.Abbreviation.Should().Be(after.Name, because: $"{ianaId} abbreviation transition #{i}");

            // Check 1 tick before and exact instant.
            SimInstant tickBefore = new(expectedInstant.UtcTicks - 1L);
            veyraZone.GetUtcOffset(tickBefore).Should().Be(before.WallOffset.ToTimeSpan());
            veyraZone.GetUtcOffset(expectedInstant).Should().Be(after.WallOffset.ToTimeSpan());
        }
    }

    [Fact]
    public void SpringForward_Gap_Shifts_Forward_By_Gap_Length()
    {
        var ny = TimeZoneRules.FromPosix(new TimeZoneId("America/New_York"), "EST5EDT,M3.2.0,M11.1.0");
        DateOnly date = new(2026, 3, 8);
        TimeOnly gapLocal = new(2, 30, 0);

        SimInstant resolved = ny.ToUtc(date, gapLocal, LocalTimeResolution.ShiftForward);
        // 02:30 EST (does not exist) shifts forward 1h -> 03:30 EDT -> 07:30 UTC.
        resolved.Should().Be(SimInstant.FromUtc(2026, 3, 8, 7, 30, 0));

        (DateOnly outDate, TimeOnly outTime, TimeSpan outOffset) = ny.ToLocal(resolved);
        outDate.Should().Be(date);
        outTime.Should().Be(new TimeOnly(3, 30, 0));
        outOffset.Should().Be(TimeSpan.FromHours(-4));
    }

    [Fact]
    public void FallBack_Overlap_Supports_Earlier_Later_And_Both()
    {
        var ny = TimeZoneRules.FromPosix(new TimeZoneId("America/New_York"), "EST5EDT,M3.2.0,M11.1.0");
        DateOnly date = new(2026, 11, 1);
        TimeOnly overlapLocal = new(1, 30, 0);

        SimInstant earlier = ny.ToUtc(date, overlapLocal, LocalTimeResolution.Earlier);
        SimInstant later = ny.ToUtc(date, overlapLocal, LocalTimeResolution.Later);
        SimInstant shiftDefault = ny.ToUtc(date, overlapLocal, LocalTimeResolution.ShiftForward);
        ImmutableArray<SimInstant> both = ny.ResolveLocal(date, overlapLocal, LocalTimeResolution.Both);

        earlier.Should().Be(SimInstant.FromUtc(2026, 11, 1, 5, 30, 0)); // 01:30 EDT (-04:00)
        later.Should().Be(SimInstant.FromUtc(2026, 11, 1, 6, 30, 0));   // 01:30 EST (-05:00)
        shiftDefault.Should().Be(earlier);
        both.Should().Equal(earlier, later);

        ny.ToLocal(earlier).Time.Should().Be(overlapLocal);
        ny.ToLocal(later).Time.Should().Be(overlapLocal);
    }

    [Fact]
    public void Piecewise_Rule_Segments_Switch_At_ValidFrom()
    {
        // Historical example: standard offset changed from UTC+0 to UTC+2 starting 2020-06-01.
        TimeZoneRules rules = new(
            new TimeZoneId("Test/Piecewise"),
            [
                new TimeZoneRuleSegment(new DateOnly(2020, 6, 1), "<P02>-2"),
                new TimeZoneRuleSegment(new DateOnly(2007, 1, 1), "UTC0"),
            ]);

        rules.GetUtcOffset(SimInstant.FromUtc(2020, 5, 31, 23, 59, 59)).Should().Be(TimeSpan.Zero);
        rules.GetUtcOffset(SimInstant.FromUtc(2020, 6, 1, 0, 0, 0)).Should().Be(TimeSpan.FromHours(2));
        rules.GetAbbreviation(SimInstant.FromUtc(2020, 6, 1, 0, 0, 0)).Should().Be("P02");
    }

    [Fact]
    public void Julian_And_ZeroBased_Posix_Rules_Evaluate_Leap_Years_Properly()
    {
        // J60 is always March 1 (Feb 29 skipped); 60 is Feb 29 in leap years? No, 0-based: 59=Feb 29, 60=Mar 1 in leap year, Mar 2 in non-leap.
        var julian = TimeZoneRules.FromPosix(new TimeZoneId("Test/J"), "STD0DST-1,J60/2,J300/2");
        julian.GetTransitions(SimInstant.FromUtc(2024, 1, 1), SimInstant.FromUtc(2025, 1, 1))[0].Instant
            .Should().Be(SimInstant.FromUtc(2024, 3, 1, 2, 0, 0));
        julian.GetTransitions(SimInstant.FromUtc(2025, 1, 1), SimInstant.FromUtc(2026, 1, 1))[0].Instant
            .Should().Be(SimInstant.FromUtc(2025, 3, 1, 2, 0, 0));

        var zeroBased = TimeZoneRules.FromPosix(new TimeZoneId("Test/N"), "STD0DST-1,59/2,300/2");
        zeroBased.GetTransitions(SimInstant.FromUtc(2024, 1, 1), SimInstant.FromUtc(2025, 1, 1))[0].Instant
            .Should().Be(SimInstant.FromUtc(2024, 2, 29, 2, 0, 0));
        zeroBased.GetTransitions(SimInstant.FromUtc(2025, 1, 1), SimInstant.FromUtc(2026, 1, 1))[0].Instant
            .Should().Be(SimInstant.FromUtc(2025, 3, 1, 2, 0, 0));
    }

    [Fact]
    public void Local_RoundTrip_Property_Across_All_NonGap_Hours_In_2026()
    {
        TimeZoneRules[] zones =
        [
            TimeZoneRules.FromPosix(new TimeZoneId("America/New_York"), "EST5EDT,M3.2.0,M11.1.0"),
            TimeZoneRules.FromPosix(new TimeZoneId("Europe/Berlin"), "CET-1CEST,M3.5.0,M10.5.0/3"),
            TimeZoneRules.FromPosix(new TimeZoneId("Australia/Sydney"), "AEST-10AEDT,M10.1.0,M4.1.0/3"),
        ];

        var start = SimInstant.FromUtc(2026, 1, 1, 0, 0, 0);
        for (int z = 0; z < zones.Length; z++)
        {
            TimeZoneRules zone = zones[z];
            for (int hour = 0; hour < 365 * 24; hour++)
            {
                SimInstant instant = start + TimeSpan.FromHours(hour);
                (DateOnly date, TimeOnly time, _) = zone.ToLocal(instant);
                ImmutableArray<SimInstant> resolved = zone.ResolveLocal(date, time, LocalTimeResolution.Both);
                resolved.Should().Contain(instant, because: $"{zone.Id} hour {hour} ({date} {time})");
            }
        }
    }
}
