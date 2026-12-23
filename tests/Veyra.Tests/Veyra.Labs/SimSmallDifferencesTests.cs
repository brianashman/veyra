using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>Small places where the simulator once differed from GNU on Ubuntu.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimSmallDifferencesTests
{
    private static SimCommands.Result Run(string line) => new SimCommands(new SimMachine()) { Interactive = false }.Run(line);

    [Theory]
    [InlineData("echo -e '\\x41\\x42'", "AB\n")]
    [InlineData("printf '%05d\\n' -42", "-0042\n")]
    [InlineData("printf '%.sx' a b", "xx")]
    [InlineData("echo a:b | cut --delimiter=: --fields=2", "b\n")]
    [InlineData("echo 'a b' | tr '[:blank:]' x", "axb\n")]
    [InlineData("readlink -m /nope/dir/x", "/nope/dir/x\n")]
    public void Prints_what_ubuntu_prints(string line, string output) => Run(line).Output.Should().Be(output);

    [Theory]
    [InlineData("readlink -f /nope/dir/x", 1, "")]
    [InlineData("ls ''", 2, "ls: cannot access '': No such file or directory\n")]
    [InlineData("ln -s loop /tmp/loop2 && ln -s /tmp/loop2 /tmp/loop && cat /tmp/loop", 1, "cat: /tmp/loop: Too many levels of symbolic links\n")]
    public void Fails_as_ubuntu_does(string line, int code, string error)
    {
        SimCommands.Result result = Run(line);
        result.Code.Should().Be(code);
        result.Error.Should().Be(error);
    }
}
