using System;
using System.Globalization;
using AwesomeAssertions;
using Veyra.Core.Primitives;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class SimInstantTests
{
    [Fact]
    public void UnixEpoch_Matches_DateTime_UnixEpoch()
    {
        SimInstant.UnixEpoch.UtcTicks.Should().Be(DateTime.UnixEpoch.Ticks);
        SimInstant.UnixEpoch.ToUnixTimeSeconds().Should().Be(0L);
        SimInstant.UnixEpoch.ToUnixTimeMilliseconds().Should().Be(0L);
        SimInstant.UnixEpoch.ToString().Should().Be("1970-01-01T00:00:00.0000000Z");
    }

    [Fact]
    public void Conversions_RoundTrip_Accurately()
    {
        DateTime utc = new(2026, 3, 15, 14, 32, 18, 456, DateTimeKind.Utc);
        utc = utc.AddTicks(7890);
        var instant = SimInstant.FromDateTimeUtc(utc);

        instant.ToDateTimeUtc().Should().Be(utc);
        instant.ToDateTimeUtc().Kind.Should().Be(DateTimeKind.Utc);
        instant.ToDateTimeOffset().UtcTicks.Should().Be(utc.Ticks);
        instant.ToDateTimeOffset().Offset.Should().Be(TimeSpan.Zero);

        DateTimeOffset dto = new(2026, 3, 15, 9, 32, 18, TimeSpan.FromHours(-5));
        var fromDto = SimInstant.FromDateTimeOffset(dto);
        fromDto.Should().Be(SimInstant.FromUtc(2026, 3, 15, 14, 32, 18));
    }

    [Fact]
    public void FromDateTimeUtc_Rejects_NonUtc_Kind()
    {
        DateTime unspecified = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        DateTime local = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Local);

        Action actUnspecified = () => SimInstant.FromDateTimeUtc(unspecified);
        Action actLocal = () => SimInstant.FromDateTimeUtc(local);

        actUnspecified.Should().Throw<ArgumentException>();
        actLocal.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void UnixTime_Negative_Floors_Toward_Negative_Infinity()
    {
        SimInstant halfSecBefore = SimInstant.UnixEpoch.Subtract(TimeSpan.FromMilliseconds(500));
        halfSecBefore.ToUnixTimeSeconds().Should().Be(-1L);
        halfSecBefore.ToUnixTimeMilliseconds().Should().Be(-500L);

        var exactBefore = SimInstant.FromUnixTimeSeconds(-10);
        exactBefore.ToUnixTimeSeconds().Should().Be(-10L);
    }

    [Fact]
    public void Arithmetic_And_Comparison_Operators_Work()
    {
        var a = SimInstant.FromUtc(2026, 5, 1, 8, 0, 0);
        SimInstant copy = a;
        SimInstant b = a + TimeSpan.FromMinutes(90);

        (b - a).Should().Be(TimeSpan.FromMinutes(90));
        (b - TimeSpan.FromMinutes(90)).Should().Be(a);
        (a < b).Should().BeTrue();
        (a <= b).Should().BeTrue();
        (b > a).Should().BeTrue();
        (b >= a).Should().BeTrue();
        (a <= copy).Should().BeTrue();
        a.CompareTo(b).Should().BeNegative();
        b.CompareTo(a).Should().BePositive();
        a.CompareTo(a).Should().Be(0);
    }

    [Fact]
    public void Formatting_And_Parsing_RoundTrip_100ns_Precision_And_Are_CultureInvariant()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            SimInstant instant = new(SimInstant.FromUtc(2026, 11, 2, 19, 45, 59, 123).UtcTicks + 4567);

            string formatted = instant.ToString();
            formatted.Should().Be("2026-11-02T19:45:59.1234567Z");

            var parsed = SimInstant.Parse(formatted);
            parsed.Should().Be(instant);

            var fromOffset = SimInstant.Parse("2026-11-02T14:45:59.1234567-05:00");
            fromOffset.Should().Be(instant);

            Span<char> buffer = stackalloc char[32];
            instant.TryFormat(buffer, out int written, default, null).Should().BeTrue();
            new string(buffer[..written]).Should().Be(formatted);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-date")]
    [InlineData("2026-01-01T12:00:00")]
    public void TryParse_Rejects_Missing_Offset_Or_Invalid_Text(string input)
    {
        SimInstant.TryParse(input, out _).Should().BeFalse();
    }
}
