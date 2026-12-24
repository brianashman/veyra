using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimUnitStatusTests
{
    private static (SimMachine, SimCommands) With(string operation)
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = operation });
        return (machine, new SimCommands(machine) { Interactive = false });
    }

    [Theory]
    [InlineData("systemctl status 1900")]
    [InlineData("sudo systemctl status 1900")]
    public void Status_OfAProcessNumber_ShowsItsUnit(string line)
    {
        (_, SimCommands shell) = With("install_runaway_process");
        SimCommands.Result result = shell.Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Contain(".service").And.Contain("Main PID: 1900 (sh)").And.Contain("Active: active (running)");
    }

    [Fact]
    public void Status_OfANumberNoProcessHas_SaysSo()
    {
        SimCommands.Result result = new SimCommands(new SimMachine()).Run("systemctl status 4242");
        result.Code.Should().Be(1);
        result.Error.Should().Be("Failed to get unit for PID 4242: PID 4242 does not belong to any loaded unit.\n");
    }

    [Fact]
    public void Restart_AfterAnEdit_WarnsUntilDaemonReload()
    {
        (SimMachine machine, SimCommands shell) = With("install_collector");
        shell.Run("sudo systemctl restart metrics-collector").Error.Should().BeEmpty();
        machine.Files[SimMachine.UnitFolder + Collector.Unit].Content += "Restart=always\n";

        SimCommands.Result stale = shell.Run("sudo systemctl restart metrics-collector");
        stale.Code.Should().Be(0);
        stale.Error.Should().Contain("changed on disk").And.Contain("systemctl daemon-reload");

        SimMachine restored = new();
        restored.Import(machine.Export());
        new SimCommands(restored).Run("systemctl status metrics-collector").Error.Should().Contain("changed on disk");

        shell.Run("sudo systemctl daemon-reload").Code.Should().Be(0);
        shell.Run("sudo systemctl restart metrics-collector").Error.Should().BeEmpty();
    }
}
