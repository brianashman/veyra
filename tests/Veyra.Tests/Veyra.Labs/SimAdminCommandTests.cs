using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

public sealed class SimAdminCommandTests
{
    private static (SimMachine Machine, SimCommands Shell) Backup()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_backup_job", Args = new() { ["data"] = "orders" } });
        return (machine, new SimCommands(machine));
    }

    [Fact]
    public void A_shell_runs_if_and_else()
    {
        SimCommands shell = Backup().Shell;
        shell.Run("sh -c 'if [ -f /etc/passwd ]; then echo yes; else echo no; fi'").Output.Should().Be("yes\n");
        shell.Run("bash -c 'if false; then echo yes; else echo no; fi'").Output.Should().Be("no\n");
        shell.Run("sh -c 'if true; then echo yes'").Code.Should().Be(2);
    }

    [Fact]
    public void A_failed_job_is_in_the_journal_once_it_has_run()
    {
        (SimMachine machine, SimCommands shell) = Backup();
        machine.Apply(new StepSpec { Op = "set_script_mode", Args = new() { ["mode"] = "644" } });
        machine.Apply(new StepSpec { Op = "run_backup_job" });
        shell.Run("systemctl is-failed veyra-backup.service").Output.Should().Be("failed\n");
        shell.Run("journalctl -u inventory").Output.Should().Be("-- No entries --\n");
    }

    [Fact]
    public void A_copy_made_by_hand_does_not_make_the_job_current()
    {
        (SimMachine machine, SimCommands shell) = Backup();
        machine.Apply(new StepSpec { Op = "set_script_source", Args = new() { ["data"] = "orders", ["source"] = "old" } });
        shell.Run("sudo cp /srv/data/orders.csv /var/backups/veyra/orders.csv").Code.Should().Be(0);
        CheckProbe probe = CheckCatalog.Probe(new ConditionSpec { Type = "backup_job_current", Args = new() { ["data"] = "orders" } });
        probe.Passes(shell.Run(probe.Command, "root").Output).Should().BeFalse();
    }

    [Fact]
    public void One_firewall_rule_can_be_added_and_deleted_by_its_handle()
    {
        (SimMachine machine, SimCommands shell) = Backup();
        machine.LoadRules("table inet t {\n  chain input {\n    type filter hook input priority 0; policy accept;\n    tcp dport 23 drop\n  }\n}\n");
        shell.Run("sudo nft add rule inet t input tcp dport 80 drop").Code.Should().Be(0);
        shell.Run("sudo nft -a list ruleset").Output.Should().Contain("tcp dport 80 drop # handle 5");
        shell.Run("sudo nft delete rule inet t input handle 5").Code.Should().Be(0);
        shell.Run("sudo nft list ruleset").Output.Should().NotContain("80");
    }
}
