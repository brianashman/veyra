using System.Text;
using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests;

public sealed class SimCompletionTests
{
    private static (SimTerminal Terminal, StringBuilder Screen, SimMachine Machine) Open(bool suggest = true)
    {
        SimMachine machine = new();
        StringBuilder screen = new();
        SimTerminal terminal = new(machine, 120, 30, t => screen.Append(t), () => { }) { Suggest = () => suggest };
        screen.Clear();
        return (terminal, screen, machine);
    }

    private static string Typed(string keys, bool suggest = true)
    {
        (SimTerminal terminal, StringBuilder screen, _) = Open(suggest);
        terminal.Write(keys);
        return screen.ToString();
    }

    private static string Faint(string text) => $"\x1b[90m{text}\x1b[0m";

    [Fact]
    public void The_rest_of_the_only_match_is_shown_and_tab_takes_it()
    {
        Typed("cat /etc/hostn").Should().Contain(Faint("ame"));
        Typed("cat /etc/hostn\t\r").Should().Contain("veyra-sim\r\n");
    }

    [Fact]
    public void Nothing_is_shown_when_it_is_turned_off()
    {
        Typed("cat /etc/hostn", suggest: false).Should().NotContain("\x1b[90m");
        Typed("cat /etc/hostn\t\r", suggest: false).Should().Contain("veyra-sim\r\n");
    }

    [Fact]
    public void Several_matches_show_only_what_they_share_and_tab_lists_them()
    {
        string screen = Typed("cat /etc/host\t");
        screen.Should().Contain("hostname  /etc/hosts");
        screen.Should().NotContain(Faint("name"));
    }

    [Fact]
    public void A_command_is_completed_after_sudo() => Typed("sudo system").Should().Contain(Faint("ctl"));

    [Fact]
    public void Unit_names_come_from_the_machine()
    {
        (SimTerminal terminal, StringBuilder screen, SimMachine machine) = Open();
        machine.Put("/etc/systemd/system/veyra-payroll.service", "[Service]\n");
        terminal.Write("systemctl status veyra-pay");
        screen.ToString().Should().Contain(Faint("roll.service"));
    }

    [Fact]
    public void An_earlier_line_is_offered_again()
    {
        (SimTerminal terminal, StringBuilder screen, _) = Open();
        terminal.Write("ls -l /etc\r");
        screen.Clear();
        terminal.Write("ls -l");
        screen.ToString().Should().Contain(Faint(" /etc"));
    }

    [Fact]
    public void Files_in_a_folder_the_learner_cannot_list_are_not_offered()
    {
        (SimTerminal terminal, StringBuilder screen, SimMachine machine) = Open();
        machine.Put("/srv/vault/answer.txt", "x\n");
        machine.Files["/srv/vault"].Mode = SimMachine.Octal("700");
        terminal.Write("cat /srv/vault/a\t");
        screen.ToString().Should().NotContain("nswer");
        screen.Clear();
        terminal.Write("\x15sudo cat /srv/vault/a");
        screen.ToString().Should().Contain(Faint("nswer.txt"));
    }

    [Fact]
    public void The_suggestion_is_removed_before_the_command_runs()
    {
        string screen = Typed("system\r");
        screen.Should().Contain("\x1b[K\r\n");
    }
}
