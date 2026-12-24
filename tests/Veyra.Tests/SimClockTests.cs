using System;
using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests;

public sealed class SimClockTests
{
    private sealed class Fixed : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 3, 8, 14, 30, 5, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static string Run(SimCommands shell, string command) => shell.Run(command).Output;

    [Fact]
    public void A_given_clock_sets_every_time_the_learner_sees()
    {
        var shell = new SimCommands(new SimMachine(new Fixed()));
        Run(shell, "date '+%F %T %Z'").Should().Be("2027-03-08 14:30:05 UTC\n");
        Run(shell, "uptime").Should().StartWith(" 14:30:05 up");
        Run(shell, "who").Should().Contain("2027-03-08 14:13");
        Run(shell, "touch note; ls -l note").Should().Contain("Mar  8 14:30");
        Run(shell, "ls -ld /etc").Should().Contain("Mar  8 14:30");
    }

    [Fact]
    public void Without_one_the_real_clock_is_used()
    {
        new SimMachine().Clock.Should().BeSameAs(TimeProvider.System);
        Run(new SimCommands(new SimMachine()), "date +%Y").Should().Be($"{DateTime.Now.Year}\n");
    }
}
