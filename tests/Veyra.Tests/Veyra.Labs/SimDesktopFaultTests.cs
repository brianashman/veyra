using System;
using System.Linq;
using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>Faults a review of the desktop found, each in the commands the desktop runs.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimDesktopFaultTests
{
    private static SimCommands Shell()
    {
        SimCommands shell = new(new SimMachine()) { Interactive = false };
        shell.Run("cd /tmp && echo one > a && echo two > b").Code.Should().Be(0);
        return shell;
    }

    [Theory]
    [InlineData("mv -n a b")]
    [InlineData("cp -n a b")]
    [InlineData("mv -i a b")]
    [InlineData("cp -i a b")]
    [InlineData("mv -fn a b")]
    [InlineData("mv --no-clobber -v a b")]
    public void A_careful_copy_or_move_keeps_both_files(string line)
    {
        SimCommands shell = Shell();
        shell.Run(line).Output.Should().BeEmpty();
        shell.Run("cat a b").Output.Should().Be("one\ntwo\n");
    }

    [Theory]
    [InlineData("echo y | mv -i a b")]
    [InlineData("mv -nf a b")]
    [InlineData("cp a b")]
    public void A_yes_or_a_plain_one_still_writes_over(string line)
    {
        SimCommands shell = Shell();
        shell.Run(line).Code.Should().Be(0);
        shell.Run("cat b").Output.Should().Be("one\n");
    }

    [Theory]
    [InlineData("chmod 755 a && cp a c", "755")]
    [InlineData("chmod 777 a && cp a c", "755")]
    [InlineData("chmod 777 a && cp -p a c", "777")]
    [InlineData("chmod 600 a && cp a c", "600")]
    [InlineData("chmod 755 a && chmod 600 b && cp a b && cp b c", "600")]
    [InlineData("mkdir d && chmod 700 d && cp -r d c", "700")]
    public void A_copy_keeps_the_permissions_cp_keeps(string line, string mode)
    {
        SimCommands shell = Shell();
        shell.Run(line).Code.Should().Be(0);
        shell.Run("stat -c %a c").Output.Should().Be(mode + "\n");
    }

    [Fact]
    public void An_owner_must_be_an_account_and_the_desktop_lists_every_group()
    {
        SimCommands shell = Shell();
        shell.Run("sudo groupadd ward").Code.Should().Be(0);
        shell.Run("sudo chown ward a").Error.Should().Contain("invalid user");
        shell.Run("sudo chown student:ward a").Code.Should().Be(0);
        string[] wanted = shell.Run("getent group").Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(':')[0]).ToArray();
        shell.Desk().Groups.Should().BeEquivalentTo(wanted);
    }

    [Fact]
    public void Touch_and_truncate_with_c_make_nothing()
    {
        SimCommands shell = Shell();
        shell.Run("touch -c gone && truncate -c -s 0 gone").Code.Should().Be(0);
        shell.Run("test -e gone").Code.Should().Be(1);
    }

    [Fact]
    public void A_long_chain_of_sudo_is_refused()
    {
        SimCommands shell = Shell();
        shell.Run(string.Concat(Enumerable.Repeat("sudo command ", 500)) + "true").Code.Should().Be(1);
    }

    [Fact]
    public void A_web_server_keeps_its_number_when_another_stops()
    {
        SimCommands shell = Shell();
        foreach ((string name, int port) in new[] { ("alpha", 8001), ("beta", 8002) })
        {
            shell.Run($"printf '[Service]\\nExecStart=/usr/bin/python3 -m http.server {port}\\n' | sudo tee /etc/systemd/system/{name}.service"
                + $" && sudo systemctl daemon-reload && sudo systemctl start {name}").Code.Should().Be(0);
        }

        int beta = shell.Desk().Processes.Single(p => p.Unit == "beta.service").Pid;
        shell.Run("sudo systemctl stop alpha").Code.Should().Be(0);
        shell.Desk().Processes.Single(p => p.Unit == "beta.service").Pid.Should().Be(beta);
        shell.Desk().Network.Listening.Should().Contain(l => l.Port == 8002 && l.Pid == beta);
    }

    [Fact]
    public void Rockys_desktop_shows_what_its_own_commands_show()
    {
        SimMachine machine = new();
        machine.Apply(new StepSpec { Op = RockyCatalog.WrongZone, Args = new() { ["port"] = "8080" } });
        SimCommands shell = new(machine) { Interactive = false };
        DeskMachine desk = shell.Desk();
        desk.Processes.Select(p => p.Name).Should().Contain(["sshd", "httpd"]).And.NotContain("systemd-resolve");
        desk.Network.Listening.Select(l => l.Port).Should().BeEquivalentTo([22, 8080]);
        shell.Run("pgrep httpd").Code.Should().Be(0);
    }
}
