using System;
using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests;

public sealed class SimHelpTests
{
    private static string Run(string command, bool terminal = false) =>
        new SimCommands(new SimMachine()) { Interactive = terminal }.Run(command).Output;

    [Fact]
    public void Every_command_is_listed_in_a_group_and_says_what_it_does()
    {
        string overview = Run("help");
        overview.Should().NotContain("Other");
        string[] words = overview.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string name in SimCommands.AllNames)
        {
            words.Should().Contain(name);
            Run($"help {name}").Should().StartWith($"{name}: ");
        }
    }

    [Fact]
    public void Groups_line_up_and_fit_an_ordinary_terminal()
    {
        foreach (string line in Run("help").Split('\n'))
        {
            line.Length.Should().BeLessThanOrEqualTo(90);
            line.Should().Be(line.TrimEnd());
        }
        Run("help network").Should().StartWith("Network\n").And.Contain("ss           listening ports");
        new SimCommands(new SimMachine()).Run("help nothing").Error.Should().Contain("no help topics match");
    }

    [Fact]
    public void Colour_is_only_for_the_screen()
    {
        Run("help", terminal: true).Should().Contain("\x1b[");
        Run("help", terminal: false).Should().NotContain("\x1b[");
        Run("help | grep Network", terminal: true).Should().NotContain("\x1b[");
    }
}
