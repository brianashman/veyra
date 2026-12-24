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
