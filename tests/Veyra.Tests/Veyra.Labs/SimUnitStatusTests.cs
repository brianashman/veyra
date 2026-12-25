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
        result.Error.Should().Be("Failed to open PID 4242: No such process\n");
    }

    [Fact]
    public void DaemonReload_ReadsADropIn()
    {
        SimMachine machine = new();
        SimCommands shell = new(machine) { Interactive = false };
        shell.Run("printf '[Service]\\nExecStart=/usr/bin/python3 -m http.server --bind ::1 8081\\n' | sudo tee /etc/systemd/system/pages.service");
        shell.Run("sudo mkdir -p /etc/systemd/system/pages.service.d");
        shell.Run("printf '[Service]\\nExecStart=\\nExecStart=/usr/bin/python3 -m http.server 8081\\n' | sudo tee /etc/systemd/system/pages.service.d/bind.conf");
        shell.Run("sudo systemctl daemon-reload").Code.Should().Be(0);
        shell.Run("sudo systemctl start pages").Code.Should().Be(0);

        shell.Run("ss -tln").Output.Should().Contain("0.0.0.0:8081").And.NotContain("[::1]:8081");
        shell.Run("systemctl cat pages").Output.Should().Contain("# /etc/systemd/system/pages.service.d/bind.conf");
        shell.Run("sudo systemctl restart pages").Error.Should().BeEmpty();
    }

    [Fact]
    public void SetProperty_OutlivesADaemonReload()
    {
        (_, SimCommands shell) = With("install_runaway_process");
        shell.Run("sudo systemctl set-property search-indexer CPUQuota=20%").Code.Should().Be(0);
        shell.Run("sudo systemctl daemon-reload").Code.Should().Be(0);
        shell.Run("systemctl show -p CPUQuotaPerSecUSec --value search-indexer").Output.Should().Be("200ms\n");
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

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimSystemctlTests
{
    private static SimCommands Busy()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        machine.Apply(new StepSpec { Op = "install_collector" });
        return new SimCommands(machine) { Interactive = false };
    }

    [Theory]
    [InlineData("systemctl", "veyra-inventory.service")]
    [InlineData("systemctl", "loaded active running")]
    [InlineData("systemctl --failed --no-pager", "metrics-export.service loaded failed failed")]
    [InlineData("systemctl list-unit-files", "UNIT FILE")]
    [InlineData("systemctl status", "State: degraded")]
    [InlineData("systemctl status sshd", "Active: active (running)")]
    [InlineData("systemctl is-active veyra-inventory metrics-export", "active\nfailed\n")]
    [InlineData("systemctl is-failed metrics-export", "failed\n")]
    public void Reading_NeedsNoRoot(string line, string expected)
    {
        SimCommands.Result result = Busy().Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Contain(expected);
    }

    [Theory]
    [InlineData("systemctl frobnicate ssh", "Unknown command verb 'frobnicate'.")]
    [InlineData("systemctl --bogus", "unrecognized option '--bogus'")]
    [InlineData("systemctl restart", "Too few arguments.")]
    [InlineData("sudo systemctl stop ssh", "locked out")]
    [InlineData("sudo systemctl mask metrics-collector", "cannot mask")]
    public void Refusals_SayWhy(string line, string expected)
    {
        SimCommands.Result result = Busy().Run(line);
        result.Code.Should().Be(1);
        result.Error.Should().Contain(expected);
    }

    [Fact]
    public void Stop_TakesSeveralUnits()
    {
        SimCommands shell = Busy();
        shell.Run("sudo systemctl stop veyra-inventory metrics-collector").Code.Should().Be(0);
        shell.Run("systemctl is-active veyra-inventory metrics-collector").Should().Match<SimCommands.Result>(r => r.Code == 3 && r.Output == "inactive\ninactive\n");
        shell.Run("systemctl -q is-active veyra-inventory").Output.Should().BeEmpty();
    }
}
