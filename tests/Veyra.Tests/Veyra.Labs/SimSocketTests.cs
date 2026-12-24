using System;
using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimSocketTests
{
    private static SimCommands Serving()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        return new SimCommands(machine) { Interactive = false };
    }

    [Theory]
    [InlineData("ss -ltn sport = :8080")]
    [InlineData("ss -ltn 'sport = :8080'")]
    [InlineData("ss -ltnH '( sport = :8080 )'")]
    public void Ss_FiltersOnAPort(string line)
    {
        SimCommands.Result result = Serving().Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Contain("127.0.0.1:8080").And.NotContain(":22 ");
    }

    [Fact]
    public void Ss_ListsUdpFirstAndRefusesOtherFilters()
    {
        SimCommands shell = Serving();
        shell.Run("ss -tulpn").Output.Split('\n')[1].Should().StartWith("udp");
        shell.Run("ss -ltn state established").Error.Should().Contain("only filters on one port");
        shell.Run("ss --bogus").Error.Should().Contain("unrecognized option '--bogus'");
    }
}

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimDigTests
{
    private static SimCommands.Result Run(string line) => new SimCommands(new SimMachine()) { Interactive = false }.Run(line);

    [Theory]
    [InlineData("dig +short localhost", "127.0.0.1\n")]
    [InlineData("dig localhost A +short", "127.0.0.1\n")]
    [InlineData("dig -x 127.0.0.1 +short", "localhost.\n")]
    [InlineData("dig +noall +answer localhost", "localhost.\t\t0\tIN\tA\t127.0.0.1\n")]
    [InlineData("dig localhost MX +short", "")]
    [InlineData("dig -t AAAA localhost +short", "")]
    public void Dig_AnswersTheTypeAsked(string line, string expected)
    {
        SimCommands.Result result = Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Be(expected);
    }

    [Fact]
    public void Dig_TellsAMissingTypeFromAMissingName()
    {
        Run("dig localhost MX").Output.Should().Contain("status: NOERROR").And.Contain("ANSWER: 0").And.Contain("IN\tMX");
        Run("dig nothing.example").Output.Should().Contain("status: NXDOMAIN");
        Run("dig +trace localhost").Error.Should().Contain("does not have the option '+trace'");
    }
}

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimNameTests
{
    [Fact]
    public void Rename_ChangesWhatTheMachineCallsItself()
    {
        SimMachine machine = new();
        machine.Rename("web-01");
        SimCommands shell = new(machine) { Interactive = false };
        shell.Run("hostname").Output.Should().Be("web-01\n");
        shell.Run("cat /etc/hostname").Output.Should().Be("web-01\n");
        shell.Run("grep 127.0.1.1 /etc/hosts").Output.Should().Be("127.0.1.1 web-01\n");
        shell.Run("uname -n").Output.Should().Be("web-01\n");
        machine.Log("systemd[1]", "x");
        machine.Journal[^1].Should().Contain(" web-01 ");
        machine.Invoking(m => m.Rename("Not A Name")).Should().Throw<ArgumentException>();
    }
}
