using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>Answers copied from Ubuntu 24.04, where the simulator used to say something else.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimRealUbuntuTests
{
    private static SimCommands.Result Run(string line) => new SimCommands(new SimMachine()) { Interactive = false }.Run(line);

    [Theory]
    [InlineData("systemctl is-active nosuch", "inactive\n", 4)]
    [InlineData("systemctl is-enabled nosuch", "not-found\n", 4)]
    [InlineData("systemctl show -p MainPID nosuch", "MainPID=0\n", 0)]
    [InlineData("lsof +L1", "", 0)]
    public void Command_AnswersLikeUbuntu(string line, string output, int code)
    {
        SimCommands.Result result = Run(line);
        result.Output.Should().Be(output);
        result.Code.Should().Be(code);
    }

    [Theory]
    [InlineData("systemctl cat nosuch", "No files found for nosuch.service.\n")]
    [InlineData("systemctl status ssh.socket", "Unit ssh.socket could not be found.\n")]
    [InlineData("systemctl daemon-reload", "Reload daemon failed: Interactive authentication required.\n")]
    [InlineData("lsof -u nosuchuser", "lsof: can't get UID for nosuchuser\n")]
    [InlineData("getent nothing", "Unknown database: nothing\nTry `getent --help' or `getent --usage' for more information.\n")]
    public void Command_RefusesLikeUbuntu(string line, string error) => Run(line).Error.Should().Be(error);

    [Fact]
    public void ListUnits_TakesAPatternAndEndsAsUbuntuDoes()
    {
        SimCommands.Result result = Run("systemctl list-units 'ss*'");
        result.Output.Should().Contain("ssh.service").And.Contain("Legend: LOAD").And.EndWith(
            "1 loaded units listed. Pass --all to see loaded but inactive units, too.\nTo show all installed unit files use 'systemctl list-unit-files'.\n");
        Run("systemctl list-units nosuch*").Output.Should().Contain("\n0 loaded units listed.").And.NotContain("Legend");
    }

    [Fact]
    public void Journalctl_UnderstandsTomorrow() => Run("journalctl --since tomorrow").Output.Should().Be("-- No entries --\n");

    [Fact]
    public void Dig_WarnsAboutAWordThatIsNoTypeAndStillAnswers() =>
        Run("dig -t BOGUS localhost +short").Output.Should().Be(";; Warning, ignoring invalid type BOGUS\n127.0.0.1\n");
}
