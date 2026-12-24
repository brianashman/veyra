using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimJournalTests
{
    private static SimCommands Failing()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        machine.Apply(new StepSpec { Op = "install_collector" });
        return new SimCommands(machine) { Interactive = false };
    }

    [Theory]
    [InlineData("journalctl -u metrics-export", "No space left on device")]
    [InlineData("journalctl -xeu metrics-export.service", "No space left on device")]
    [InlineData("journalctl --unit=metrics-export --no-pager", "Failed with result")]
    [InlineData("systemctl status metrics-export", "No space left on device")]
    [InlineData("journalctl -u veyra-inventory", "listening on 8080")]
    [InlineData("journalctl -p warning -b", "Failed with result")]
    [InlineData("journalctl --since '10 minutes ago'", "listening on 8080")]
    [InlineData("journalctl --since today -n 1", "metrics-export")]
    public void Journal_FindsTheLines(string line, string expected)
    {
        SimCommands.Result result = Failing().Run(line);
        result.Output.Should().Contain(expected);
    }

    [Fact]
    public void Journal_KeepsToTheUnitAsked()
    {
        SimCommands shell = Failing();
        shell.Run("journalctl -u veyra-inventory").Output.Should().NotContain("collector");
        shell.Run("journalctl -u nginx").Output.Should().Be("-- No entries --\n");
        shell.Run("journalctl -p err").Output.Should().Be("-- No entries --\n");
        shell.Run("journalctl --since '2000-01-01' --until '2000-01-02'").Output.Should().Be("-- No entries --\n");
        shell.Run("journalctl -o cat -n 1 -u veyra-inventory").Output.Should().Be("listening on 8080\n");
        shell.Run("journalctl -u metrics-export -r -o cat").Output.Should().StartWith("metrics-export.service: Failed");
    }

    [Theory]
    [InlineData("journalctl -z", "journalctl: invalid option -- 'z'\n")]
    [InlineData("journalctl -p loud", "Unknown log level loud\n")]
    [InlineData("journalctl --since soon", "Failed to parse timestamp: soon\n")]
    public void Journal_SaysWhatIsWrong(string line, string error)
    {
        SimCommands.Result result = Failing().Run(line);
        result.Code.Should().Be(1);
        result.Error.Should().Be(error);
    }
}
