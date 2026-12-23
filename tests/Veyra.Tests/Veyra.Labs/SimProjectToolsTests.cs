using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>What the guided projects need from the simulated server, as Ubuntu 26.04 prints it.</summary>
public sealed class SimProjectToolsTests
{
    private static (SimMachine Machine, SimCommands Shell) Site(string restart = "")
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_status_site", Args = { ["team"] = "design", ["port"] = "8081", ["bind"] = "127.0.0.1" } });
        SimCommands shell = new(machine);
        if (restart.Length > 0)
        {
            shell.Run($"sudo sed -i 's/^User=webpage$/User=webpage\\n{restart}/' /etc/systemd/system/status-page.service").Code.Should().Be(0);
            shell.Run("sudo systemctl daemon-reload").Code.Should().Be(0);
        }
        return (machine, shell);
    }

    [Theory]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    [InlineData("", "--signal=KILL", "failed")]
    [InlineData("Restart=on-failure", "--signal=KILL", "active")]
    [InlineData("Restart=on-abort", "-s SIGKILL", "active")]
    [InlineData("Restart=on-abnormal", "--signal=9", "active")]
    [InlineData("Restart=on-success", "--signal=KILL", "failed")]
    [InlineData("Restart=on-failure", "", "inactive")]
    [InlineData("Restart=always", "", "active")]
    public void KillingAService_LeavesItAsRestartSays(string restart, string signal, string state)
    {
        (_, SimCommands shell) = Site(restart);
        shell.Run($"sudo systemctl kill {signal} status-page").Should().BeEquivalentTo(new SimCommands.Result(""));
        shell.Run("systemctl is-active status-page").Output.Should().Be(state + "\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void KillAndResetFailed_AnswerAsSystemctlDoes()
    {
        (SimMachine machine, SimCommands shell) = Site();
        shell.Run("systemctl kill status-page").Error.Should().Be("Failed to kill unit status-page.service: Interactive authentication required.\n");
        shell.Run("sudo systemctl kill nosuch").Error.Should().Be("Failed to kill unit nosuch.service: Unit nosuch.service not loaded.\n");
        shell.Run("sudo systemctl reset-failed nosuch").Error.Should().Be("Failed to reset failed state of unit nosuch.service: Unit nosuch.service not loaded.\n");

        shell.Run("sudo systemctl kill --signal=KILL status-page").Code.Should().Be(0);
        machine.Journal.Should().Contain(l => l.Contains("Main process exited, code=killed, status=9/KILL"));
        // Nothing runs any more, so a second kill has nothing to do and says nothing.
        shell.Run("sudo systemctl kill --signal=KILL status-page").Should().BeEquivalentTo(new SimCommands.Result(""));
        shell.Run("sudo systemctl reset-failed status-page").Code.Should().Be(0);
        shell.Run("systemctl is-active status-page").Output.Should().Be("inactive\n");
        shell.Run("sudo systemctl kill --signal=NOPE status-page").Error.Should().Be("Failed to parse signal string NOPE.\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Show_GivesSystemdsDefaultsForWhatAUnitLeavesOut()
    {
        (_, SimCommands shell) = Site();
        shell.Run("systemctl show -p Restart --value status-page").Output.Should().Be("no\n");
        shell.Run("systemctl show -p RestartUSec --value status-page").Output.Should().Be("100ms\n");
        (_, SimCommands slow) = Site("RestartSec=10");
        slow.Run("systemctl show -p RestartUSec --value status-page").Output.Should().Be("10s\n");
        // As systemd 259 printed them.
        Site("RestartSec=2s 500ms").Shell.Run("systemctl show -p RestartUSec --value status-page").Output.Should().Be("2.500000s\n");
        Site("RestartSec=90").Shell.Run("systemctl show -p RestartUSec --value status-page").Output.Should().Be("1min 30s\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void SilentCurl_KeepsItsErrorsToItself()
    {
        (_, SimCommands shell) = Site();
        shell.Run("curl -s http://127.0.0.1:8099/").Should().BeEquivalentTo(new SimCommands.Result("", 7));
        shell.Run("curl -s -o /dev/null -w '%{http_code}\\n' http://127.0.0.1:8099/").Should().BeEquivalentTo(new SimCommands.Result("000\n", 7));
        shell.Run("curl -sS http://127.0.0.1:8099/").Error.Should().StartWith("curl: (7) Failed to connect to 127.0.0.1 port 8099");
        shell.Run("curl http://127.0.0.1:8099/").Error.Should().StartWith("curl: (7)");
        shell.Run("curl -s http://127.0.0.1:8081/index.html").Output.Should().Be("<h1>design status: all systems normal</h1>\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Gpasswd_SaysWhatItDoes()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_shared_folder" });
        SimCommands shell = new(machine);
        shell.Run("sudo gpasswd -d priya reports").Output.Should().Be("Removing user priya from group reports\n");
        SimCommands.Result again = shell.Run("sudo gpasswd -d priya reports");
        again.Output.Should().Be("Removing user priya from group reports\n");
        again.Error.Should().Be("gpasswd: user 'priya' is not a member of 'reports'\n");
        again.Code.Should().Be(3);
        shell.Run("sudo gpasswd -a priya reports").Output.Should().Be("Adding user priya to group reports\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Chage_ListsTheExpiryDayItWasGiven()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_shared_folder" });
        SimCommands shell = new(machine);
        string Expires() => shell.Run("sudo chage -l priya").Output.Split('\n').Single(l => l.StartsWith("Account expires", StringComparison.Ordinal));

        shell.Run("sudo chage -l priya").Output.Should().Contain("Number of days of warning before password expires\t: 7\n");
        Expires().Should().Be("Account expires\t\t\t\t\t\t: never");
        shell.Run("sudo chage -E 0 priya").Code.Should().Be(0);
        Expires().Should().EndWith(": Jan 01, 1970");
        shell.Run("sudo usermod -e 1 priya").Code.Should().Be(0);
        Expires().Should().EndWith(": Jan 02, 1970");
        shell.Run("sudo chage -E 2099-05-01 priya").Code.Should().Be(0);
        Expires().Should().EndWith(": May 01, 2099");
        machine.ExpiredUsers["priya"].Should().BeFalse();
        shell.Run("sudo chage -E -1 priya").Code.Should().Be(0);
        Expires().Should().EndWith(": never");
        shell.Run("chage -l priya").Error.Should().Be("chage: Permission denied.\n");

        SimMachine reloaded = new();
        shell.Run("sudo chage -E 5 priya");
        reloaded.Import(machine.Export());
        new SimCommands(reloaded).Run("sudo chage -l priya").Output.Should().Contain(": Jan 06, 1970");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Sed_ReadsEscapesInTheReplacementAsGnuSedDoes()
    {
        SimCommands shell = new(new SimMachine());
        shell.Write("/tmp/u", "a\nUser=x\nb\n", "root").Should().BeNull();
        shell.Run("sudo sed -i 's/^User=x$/User=x\\nRestart=on-failure/' /tmp/u").Code.Should().Be(0);
        shell.Run("cat /tmp/u").Output.Should().Be("a\nUser=x\nRestart=on-failure\nb\n");
        shell.Run("echo 'a&b' | sed 's/a/[&]\\t\\&/'").Output.Should().Be("[a]\t&&b\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void Chmod_KeepsAFoldersSetgidBitUnlessFiveDigitsClearIt()
    {
        SimCommands shell = new(new SimMachine());
        shell.Run("sudo mkdir /srv/d").Code.Should().Be(0);
        shell.Run("sudo chmod 2770 /srv/d && sudo chmod 770 /srv/d && stat -c %a /srv/d").Output.Should().Be("2770\n");
        shell.Run("sudo chmod 3770 /srv/d && sudo chmod 0770 /srv/d && stat -c %a /srv/d").Output.Should().Be("2770\n");
        shell.Run("sudo chmod 00770 /srv/d && stat -c %a /srv/d").Output.Should().Be("770\n");
        shell.Run("sudo touch /srv/f && sudo chmod 2770 /srv/f && sudo chmod 770 /srv/f && stat -c %a /srv/f").Output.Should().Be("770\n");
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void NftListRuleset_PrintsTheRulesAsNftDoes()
    {
        // What nft 1.1 on Ubuntu 26.04 printed for this file.
        const string File = "#!/usr/sbin/nft -f\nflush ruleset\n# my rules\ntable inet filter {\n    chain input {\n        type filter hook input priority 0; policy drop;\n"
            + "        ct state related,established accept\n        iif lo accept   # loopback\n        tcp dport ssh counter accept;\n        icmp type echo-request accept\n    }\n"
            + "    chain forward {\n        type filter hook forward priority 0;\n    }\n}\n";
        const string Shown = "table inet filter {\n\tchain input {\n\t\ttype filter hook input priority filter; policy drop;\n\t\tct state established,related accept\n"
            + "\t\tiif \"lo\" accept\n\t\ttcp dport 22 counter packets 0 bytes 0 accept\n\t\ticmp type echo-request accept\n\t}\n\n\tchain forward {\n"
            + "\t\ttype filter hook forward priority filter; policy accept;\n\t}\n}\n";
        SimMachine machine = new();
        SimCommands shell = new(machine);
        shell.Write("/tmp/r.nft", File, "root").Should().BeNull();
        shell.Run("sudo nft -f /tmp/r.nft").Code.Should().Be(0);
        shell.Run("sudo nft list ruleset").Output.Should().Be(Shown);
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void EnablingTheFirewall_SaysWhichLinkItMade()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        machine.Apply(new StepSpec { Op = "set_firewall", Args = { ["port"] = "8080", ["mode"] = "block" } });
        SimCommands shell = new(machine);
        shell.Run("sudo systemctl enable nftables").Output.Should().BeEmpty();
        shell.Run("sudo systemctl disable nftables").Output.Should().Be("Removed '/etc/systemd/system/sysinit.target.wants/nftables.service'.\n");
        shell.Run("sudo systemctl enable nftables").Output.Should()
            .Be("Created symlink '/etc/systemd/system/sysinit.target.wants/nftables.service' → '/usr/lib/systemd/system/nftables.service'.\n");
    }

    private static string Listed(string rules) => "table inet filter {\n\tchain input {\n\t\ttype filter hook input priority filter; policy drop;\n"
        + "\t\tct state established,related accept\n\t\tiif \"lo\" accept\n" + rules + "\t}\n}\n";

    [Theory]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    [InlineData("\t\ttcp dport 22 accept\n", true)]
    [InlineData("\t\ttcp dport 22 counter packets 0 bytes 0 accept comment \"admins\"\n", true)]
    [InlineData("\t\tip saddr 10.66.0.0/16 tcp dport 22 accept\n\t\tmeta l4proto icmp accept\n", true)]
    [InlineData("\t\ttcp dport vmap { 22 : accept, 23 : drop }\n", true)]
    [InlineData("\t\tiif \"lo\" tcp dport 8410 accept\n\t\ttcp dport 22 accept\n", true)]
    [InlineData("\t\tjump admin\n\t}\n\tchain admin {\n\t\ttcp dport 22 accept\n", true)]
    [InlineData("\t\ttcp dport { 22, 80 } accept\n", false)]
    [InlineData("\t\ttcp dport 22 accept\n\t\ttcp dport 8410 accept\n", false)]
    [InlineData("\t\ttcp dport 22 accept\n\t\tct state new accept\n", false)]
    [InlineData("\t\ttcp dport 22 accept\n\t\tudp dport 53 accept\n", false)]
    [InlineData("\t\ttcp dport 22 accept\n\t\taccept\n", false)]
    [InlineData("\t\ttcp dport 2222 accept\n", false)]
    [InlineData("\t\ttcp dport 22 drop\n\t\ttcp dport 22 accept\n", false)]
    [InlineData("\t\tjump admin\n\t}\n\tchain admin {\n\t\ttcp dport 1-9999 accept\n", false)]
    public void OnlySshGetsIn_ReadsWhatNftPrints(string rules, bool only) =>
        NetworkFaults.OnlySshGetsIn(Listed(rules), 8410).Should().Be(only);

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void OnlySshGetsIn_NeedsADefaultOfDropForBothKindsOfAddress()
    {
        static string Table(string family, string policy) => $"table {family} filter {{\n\tchain input {{\n\t\ttype filter hook input priority filter; policy {policy};\n\t\ttcp dport 22 accept\n\t}}\n}}\n";
        NetworkFaults.OnlySshGetsIn(Table("ip", "drop"), 8410).Should().BeFalse();
        NetworkFaults.OnlySshGetsIn(Table("ip", "drop") + Table("ip6", "drop"), 8410).Should().BeTrue();
        NetworkFaults.OnlySshGetsIn(Table("inet", "accept"), 8410).Should().BeFalse();
        // A second base chain that turns SSH away shuts it out, whatever the first one says.
        NetworkFaults.OnlySshGetsIn(Table("inet", "drop") + "table inet old {\n\tchain input {\n\t\ttype filter hook input priority filter; policy accept;\n\t\ttcp dport 22 drop\n\t}\n}\n", 8410)
            .Should().BeFalse();
        NetworkFaults.OnlySshGetsIn("", 8410).Should().BeFalse();
    }

    [Theory]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    [InlineData("site_recovers", "status-page")]
    [InlineData("site_copy_runs", "nightly-backup")]
    [InlineData("site_copy_previous", "nightly-backup")]
    [InlineData("health_records_ok", "health-check")]
    [InlineData("health_records_failure", "health-check")]
    [InlineData("timer_unit_often", "health-check")]
    public void ProjectChecks_TakeOnlyTheirOwnUnits(string type, string unit)
    {
        CheckCatalog.Probe(new ConditionSpec { Type = type, Args = { ["unit"] = unit } }).Command.Should().Contain(unit);
        FluentActions.Invoking(() => CheckCatalog.Probe(new ConditionSpec { Type = type, Args = { ["unit"] = "sshd; rm -rf /" } }))
            .Should().Throw<InvalidDataException>();
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public void AccountChecks_ReadTheDayChagePrints()
    {
        CheckProbe expired = CheckCatalog.Probe(new ConditionSpec { Type = "account_expired", Args = { ["user"] = "priya" } });
        CheckProbe working = CheckCatalog.Probe(new ConditionSpec { Type = "account_not_expired", Args = { ["user"] = "priya" } });
        const string Gone = "Last password change\t\t\t\t\t: Dec 23, 2026\nAccount expires\t\t\t\t\t\t: Jan 01, 1970\n";
        const string Later = "Account expires\t\t\t\t\t\t: May 01, 2099\n";
        const string Never = "Account expires\t\t\t\t\t\t: never\n";
        (expired.Passes(Gone), expired.Passes(Later), expired.Passes(Never), expired.Passes("")).Should().Be((true, false, false, false));
        (working.Passes(Gone), working.Passes(Later), working.Passes(Never), working.Passes("")).Should().Be((false, true, true, false));
        FluentActions.Invoking(() => CheckCatalog.Probe(new ConditionSpec { Type = "account_expired", Args = { ["user"] = "root" } })).Should().Throw<InvalidDataException>();
    }
}
