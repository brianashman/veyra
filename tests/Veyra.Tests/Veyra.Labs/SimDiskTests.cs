using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimDiskTests
{
    private static SimCommands With(params string[] operations)
    {
        SimMachine machine = new();
        foreach (string op in operations)
        {
            machine.Apply(new StepSpec { Op = op });
        }
        return new SimCommands(machine) { Interactive = false };
    }

    [Theory]
    [InlineData("du -sh /var/log/collector", "0\t/var/log/collector\n")]
    [InlineData("sudo du -sh /var/log/collector/", "0\t/var/log/collector/\n")]
    public void Du_DoesNotCountADeletedFileThatIsStillOpen(string line, string expected)
    {
        SimCommands shell = With(OperationCatalog.InstallCollector);
        shell.Run(line).Output.Should().Be(expected);
    }

    [Theory]
    [InlineData("sudo lsof | grep deleted")]
    [InlineData("sudo lsof +L1")]
    [InlineData("sudo lsof -nP +L1")]
    [InlineData("sudo lsof /var/log/collector")]
    [InlineData("sudo lsof -p 2100")]
    [InlineData("sudo lsof -c sleep")]
    public void Lsof_ShowsTheDeletedLogThatIsStillOpen(string line)
    {
        SimCommands shell = With(OperationCatalog.InstallCollector);
        SimCommands.Result result = shell.Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Contain("2100").And.Contain("4194304").And.Contain("/var/log/collector/debug.log (deleted)");
    }

    [Fact]
    public void Lsof_DropsTheDeletedLogOnceTheSpaceIsBack()
    {
        SimCommands shell = With(OperationCatalog.InstallCollector);
        shell.Run("lsof +L1").Code.Should().Be(1, "another user's process is hidden without sudo");
        shell.Run("sudo systemctl restart metrics-collector").Code.Should().Be(0);
        SimCommands.Result result = shell.Run("sudo lsof +L1");
        result.Code.Should().Be(1);
        result.Output.Should().BeEmpty();
    }

    [Fact]
    public void Du_PrintsFoldersAfterWhatTheyHold()
    {
        SimCommands shell = With();
        shell.Run("mkdir -p /tmp/a/b && echo hi > /tmp/a/b/one && echo hello > /tmp/a/two && touch /tmp/a/none").Code.Should().Be(0);
        shell.Run("du /tmp/a").Output.Should().Be("8\t/tmp/a/b\n16\t/tmp/a\n");
        shell.Run("du -ah /tmp/a").Output.Should().Be(
            "4.0K\t/tmp/a/b/one\n8.0K\t/tmp/a/b\n0\t/tmp/a/none\n4.0K\t/tmp/a/two\n16K\t/tmp/a\n");
        shell.Run("du -sh /tmp/a").Output.Should().Be("16K\t/tmp/a\n");
        shell.Run("du -h --max-depth=0 /tmp/a").Output.Should().Be("16K\t/tmp/a\n");
        shell.Run("du -d 1 /tmp/a").Output.Should().Be("8\t/tmp/a/b\n16\t/tmp/a\n");
        shell.Run("du -b /tmp/a/two").Output.Should().Be("6\t/tmp/a/two\n");
        shell.Run("du -sch /tmp/a/b /tmp/a/two").Output.Should().Be("8.0K\t/tmp/a/b\n4.0K\t/tmp/a/two\n12K\ttotal\n");
        shell.Run("cd /tmp/a && du -sh").Output.Should().Be("16K\t.\n");
        shell.Run("du -ah /tmp/a | sort -h | tail -n 1").Output.Should().Be("16K\t/tmp/a\n");
    }

    [Fact]
    public void Du_SeesTheDumpThatFillsTheBackupDisk()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_backup_job", Args = { ["data"] = "orders" } });
        machine.Apply(new StepSpec { Op = "fill_backup_disk" });
        SimCommands shell = new(machine) { Interactive = false };
        shell.Run("sudo du -sh /var/backups/veyra").Output.Should().Be("2.0M\t/var/backups/veyra\n");
        shell.Run("sudo du -ah /var/backups/veyra").Output.Should().Contain("2.0M\t/var/backups/veyra/debug-dump.bin\n");
        shell.Run("sudo ls -l /var/backups/veyra").Output.Should().Contain("2093056");
    }

    [Theory]
    [InlineData("du /nowhere", "du: cannot access '/nowhere': No such file or directory\n")]
    [InlineData("du -z /tmp", "du: invalid option -- 'z'\nTry 'du --help' for more information.\n")]
    [InlineData("du --inodes /tmp", "du: the simulated server does not have the option '--inodes'\nTry 'du --help' for more information.\n")]
    [InlineData("du -sa /tmp", "du: cannot both summarize and show all entries\nTry 'du --help' for more information.\n")]
    public void Du_SaysWhatIsWrong(string line, string error)
    {
        SimCommands.Result result = With().Run(line);
        result.Code.Should().Be(1);
        result.Error.Should().Be(error);
    }

    [Fact]
    public void Du_GoesOnPastAFolderItMayNotRead()
    {
        SimCommands shell = With();
        shell.Run("sudo mkdir /tmp/private && sudo chmod 700 /tmp/private").Code.Should().Be(0);
        SimCommands.Result result = shell.Run("du /tmp");
        result.Code.Should().Be(1);
        result.Error.Should().Be("du: cannot read directory '/tmp/private': Permission denied\n");
        result.Output.Should().Contain("\t/tmp\n");
    }
}
