using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>[sets] in file names, here strings and background jobs.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimShellPatternTests
{
    private static SimCommands Shell()
    {
        SimCommands shell = new(new SimMachine()) { Interactive = false };
        shell.Run("mkdir w && cd w && touch a1 b1 c1");
        return shell;
    }

    [Theory]
    [InlineData("ls [ab]*", "a1\nb1\n")]
    [InlineData("ls [!ab]*", "c1\n")]
    [InlineData("echo [z]*", "[z]*\n")]
    [InlineData("echo '[ab]*' [ x ]", "[ab]* [ x ]\n")]
    [InlineData("[ -f a1 ] && echo yes", "yes\n")]
    [InlineData("cat <<< hello", "hello\n")]
    [InlineData("echo http://host/?a=1&b=2", "http://host/?a=1&b=2\n")]
    public void Prints_what_bash_prints(string line, string output) => Shell().Run(line).Output.Should().Be(output);

    [Fact]
    public void A_background_job_is_refused_in_words()
    {
        SimCommands.Result result = Shell().Run("echo hi &");
        result.Code.Should().Be(2);
        result.Error.Should().Be("bash: background jobs are not supported on the simulated server\n");
    }
}
