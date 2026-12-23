using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>Whatever is typed, the simulated server answers; and links, listings and mount points behave.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimRobustnessTests
{
    private static SimCommands Shell()
    {
        SimCommands shell = new(new SimMachine()) { Interactive = false };
        shell.Run("mkdir -p w/d/sub && cd w && printf 'inside\\n' > d/sub/f");
        return shell;
    }

    [Theory]
    [InlineData("printf 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaab\\n' | grep -E '(a+)+$'")]
    [InlineData("sort -k 99999999999 d/sub/f")]
    [InlineData("find . -name '['")]
    [InlineData("grep -E '(' d/sub/f")]
    [InlineData("echo a | awk -F '((' '{print $1}'")]
    [InlineData("head -n 99999999999 d/sub/f")]
    public void No_typed_command_throws(string line)
    {
        SimCommands shell = Shell();
        shell.Invoking(s => s.Run(line)).Should().NotThrow();
        shell.Run("echo still here").Output.Should().Be("still here\n");
    }

    [Theory]
    [InlineData("cat L/f", "inside\n")]
    [InlineData("test -f L/f && echo yes", "yes\n")]
    [InlineData("echo new > L/g && cat d/sub/g", "new\n")]
    public void Links_to_folders_are_followed_inside_a_path(string line, string output)
    {
        SimCommands shell = Shell();
        shell.Run("ln -s d/sub L").Code.Should().Be(0);
        shell.Run(line).Output.Should().Be(output);
    }

    [Fact]
    public void Links_that_loop_do_not_hang()
    {
        SimCommands shell = Shell();
        shell.Run("ln -s a/b a");
        shell.Invoking(s => s.Run("cat a/b/c")).Should().NotThrow();
    }

    [Fact]
    public void Ls_sorts_by_size_reverses_and_recurses()
    {
        SimCommands shell = Shell();
        shell.Run("printf 'x' > d/small && printf 'xxxxxxxxxx' > d/big && rm d/sub/f && rmdir d/sub");
        shell.Run("ls -S d").Output.Should().Be("big\nsmall\n");
        shell.Run("ls -r d").Output.Should().Be("small\nbig\n");
        shell.Run("mkdir d/more && touch d/more/deep && ls -R d").Output.Should().Be("d:\nbig\nmore\nsmall\n\nd/more:\ndeep\n");
    }

    [Fact]
    public void A_folder_is_only_busy_when_something_is_mounted_there() =>
        Shell().Run("sudo mkdir -p /var/lib/shop && sudo rmdir /var/lib/shop && echo gone").Output.Should().Be("gone\n");

    [Theory]
    [InlineData("echo a:b,c | awk -F '[:,]' '{print $2}'", "b\n")]
    [InlineData("cat /dev/null && echo ok", "ok\n")]
    [InlineData("printf '1K\\n2000\\n1M\\n' | sort -h", "2000\n1K\n1M\n")]
    public void Small_differences_from_ubuntu_are_gone(string line, string output) => Shell().Run(line).Output.Should().Be(output);
}
