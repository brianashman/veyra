using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimSystemToolsTests
{
    private static (SimMachine, SimCommands) Installed()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        return (machine, new SimCommands(machine));
    }

    [Theory]
    [InlineData("uptime", "load average:")]
    [InlineData("free -h", "Mem:")]
    [InlineData("uname -r", "-generic")]
    [InlineData("uname -a", "Linux veyra-sim")]
    [InlineData("top -bn1", "COMMAND")]
    [InlineData("who", "student")]
    [InlineData("w", "WHAT")]
    [InlineData("date +%Y-%m-%d", "-")]
    [InlineData("env", "HOME=/home/student")]
    [InlineData("which ls", "/usr/bin/ls")]
    [InlineData("man kill", "send a signal")]
    [InlineData("lsblk", "sda2")]
    [InlineData("mount", "/dev/sda2 on / type ext4")]
    [InlineData("sudo dmesg", "Linux version")]
    [InlineData("help", "uptime")]
    public void Command_PrintsWhatUbuntuWould(string line, string expected)
    {
        SimCommands.Result result = new SimCommands(new SimMachine()).Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Contain(expected);
    }

    [Theory]
    [InlineData("dmesg", 1, "Operation not permitted")]
    [InlineData("man frobnicate", 16, "No manual entry for frobnicate")]
    [InlineData("kill 4242", 1, "bash: kill: (4242) - No such process")]
    [InlineData("kill 1", 1, "bash: kill: (1) - Operation not permitted")]
    [InlineData("uname -z", 1, "invalid option")]
    public void Command_FailsAsUbuntuWould(string line, int code, string error)
    {
        SimCommands.Result result = new SimCommands(new SimMachine()).Run(line);
        result.Code.Should().Be(code);
        result.Error.Should().Contain(error);
    }

    [Fact]
    public void ProcessTools_AgreeWithTheService()
    {
        (_, SimCommands shell) = Installed();
        shell.Run("pidof python3").Output.Should().Be("1412\n");
        shell.Run("pgrep -f server.py").Output.Should().Be("1412\n");
        shell.Run("lsof -i :8080").Code.Should().Be(1);
        shell.Run("sudo lsof -i :8080").Output.Should().Contain("veyrasvc").And.Contain("localhost:http-alt (LISTEN)");
        shell.Run("sudo lsof -t -i:8080").Output.Should().Be("1412\n");
    }

    [Theory]
    [InlineData("sudo kill 1412", "inactive\n")]
    [InlineData("sudo kill -9 1412", "failed\n")]
    [InlineData("sudo pkill -KILL python3", "failed\n")]
    public void Kill_StopsTheServiceAsSystemdWouldSeeIt(string line, string state)
    {
        (SimMachine machine, SimCommands shell) = Installed();
        shell.Run(line).Code.Should().Be(0);
        shell.Run("systemctl is-active veyra-inventory").Output.Should().Be(state);
        machine.ListeningPort.Should().Be(0);
        shell.Run("pgrep python3").Code.Should().Be(1);
    }

    [Fact]
    public void Kill_WithoutSudo_LeavesAnotherUsersProcess()
    {
        (SimMachine machine, SimCommands shell) = Installed();
        shell.Run("kill 1412").Error.Should().Contain("Operation not permitted");
        machine.Active.Should().BeTrue();
    }

    [Fact]
    public void Kill_EndsTheRunawayLoop()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = OperationCatalog.InstallRunaway });
        SimCommands shell = new(machine);
        shell.Run("uptime").Output.Should().Contain("load average: 1.02");
        shell.Run("sudo kill 1900").Code.Should().Be(0);
        shell.Run("uptime").Output.Should().Contain("load average: 0.00");
    }

    [Fact]
    public void Ps_takes_the_everyday_forms_and_sorts_by_processor()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = OperationCatalog.InstallRunaway });
        SimCommands shell = new(machine) { Interactive = false };
        shell.Run("ps").Output.Should().Be("  PID TTY          TIME CMD\n 2001 pts/0    00:00:00 bash\n 2002 pts/0    00:00:00 ps\n");
        shell.Run("ps aux --sort=-%cpu | head -2").Output.Should().StartWith("USER       PID %CPU %MEM    VSZ   RSS TTY      STAT START   TIME COMMAND\nnobody    1900 99.3");
        shell.Run("ps -ef").Output.Should().StartWith("UID        PID  PPID  C STIME TTY          TIME CMD\nroot         1     0  0 ");
        shell.Run("ps -C sh -o pid,comm").Output.Should().Be("  PID COMMAND\n 1900 sh\n");
        shell.Run("ps -q").Error.Should().StartWith("error: List of process IDs must follow -q.");
    }

    [Fact]
    public void Kill_lists_every_signal_as_bash_does()
    {
        SimCommands shell = new(new SimMachine());
        string list = shell.Run("kill -l").Output;
        list.Should().StartWith(" 1) SIGHUP\t 2) SIGINT\t 3) SIGQUIT\t 4) SIGILL\t 5) SIGTRAP\n").And.EndWith("63) SIGRTMAX-1\t64) SIGRTMAX\t\n");
        shell.Run("kill -l 9; kill -l KILL").Output.Should().Be("KILL\n9\n");
        shell.Run("kill -BOGUS 1").Error.Should().Be("bash: kill: BOGUS: invalid signal specification\n");
        shell.Run("kill abc").Error.Should().Be("bash: kill: abc: arguments must be process or job IDs\n");
    }

    [Fact]
    public void Killing_the_collector_frees_the_space_its_deleted_log_held()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = OperationCatalog.InstallCollector });
        SimCommands shell = new(machine);
        machine.CollectorHoldsSpace.Should().BeTrue();
        shell.Run("sudo kill -STOP 2100").Code.Should().Be(0);
        machine.CollectorHoldsSpace.Should().BeTrue();
        shell.Run("sudo kill 2100").Code.Should().Be(0);
        machine.CollectorHoldsSpace.Should().BeFalse();
        shell.Run("sudo ls /proc/2100/fd").Output.Should().BeEmpty();
    }
}
