using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>Everyday typing, with the answers Ubuntu 24.04 gave to the same lines.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimEverydayTests
{
    private static SimCommands Shell()
    {
        SimCommands shell = new(new SimMachine()) { Interactive = false };
        shell.Run("cd /tmp && printf 'alpha\\nbeta\\ngamma\\nbeta\\n' > f && printf 'alpha\\ngamma\\n' > g").Code.Should().Be(0);
        return shell;
    }

    [Theory]
    [InlineData("sed -n '2p' f", "beta\n")]
    [InlineData("sed -n '2,3p' f", "beta\ngamma\n")]
    [InlineData("sed -n '$p' f", "beta\n")]
    [InlineData("sed '1,3d' f", "beta\n")]
    [InlineData("sed -n '/alpha/,/gamma/p' f", "alpha\nbeta\ngamma\n")]
    [InlineData("sed '/beta/!d' f", "beta\nbeta\n")]
    [InlineData("sed -n 's/beta/x/p' f", "x\nx\n")]
    [InlineData("sed -e 's/alpha/1/' -e 's/beta/2/' f", "1\n2\ngamma\n2\n")]
    [InlineData("echo /a/b/c | sed 's/.*\\///'", "c\n")]
    [InlineData("echo '(x)' | sed 's/(x)/y/'", "y\n")]
    [InlineData("echo alpha | sed 's/\\(al\\)pha/\\1/'", "al\n")]
    [InlineData("X=hello; echo \"$X world\"", "hello world\n")]
    [InlineData("export Z=1; env | grep '^Z='", "Z=1\n")]
    [InlineData("Z=1; unset Z; echo \"[$Z]\"", "[]\n")]
    [InlineData("echo \"lines: $(wc -l < f)\"", "lines: 4\n")]
    [InlineData("echo `echo back`", "back\n")]
    [InlineData("echo \"$(echo 'a   b')\"", "a   b\n")]
    [InlineData("echo $(echo 'a   b')", "a b\n")]
    [InlineData("echo $(echo $(echo deep))", "deep\n")]
    [InlineData("echo '$(not)'", "$(not)\n")]
    [InlineData("x=$(false); echo $?", "1\n")]
    [InlineData("command -v nothinghere || echo missing", "missing\n")]
    [InlineData("id -un", "student\n")]
    [InlineData("groups student", "student : student sudo\n")]
    [InlineData("printf 'a\\nb\\n' | xargs -n 1 echo x", "x a\nx b\n")]
    [InlineData("diff f g", "2d1\n< beta\n4d2\n< beta\n")]
    [InlineData("diff g f", "1a2\n> beta\n2a4\n> beta\n")]
    [InlineData("mkdir -pv m/n", "mkdir: created directory 'm'\nmkdir: created directory 'm/n'\n")]
    [InlineData("mkdir -p m/n; rm -rv m", "removed directory 'm/n'\nremoved directory 'm'\n")]
    [InlineData("cp -v f h", "'f' -> 'h'\n")]
    [InlineData("mv -v g h", "renamed 'g' -> 'h'\n")]
    [InlineData("head -1 /etc/passwd", "root:x:0:0::/root:/bin/bash\n")]
    public void Line_PrintsWhatUbuntuPrints(string line, string expected) => Shell().Run(line).Output.Should().Be(expected);

    [Theory]
    [InlineData("cat /etc/shadow", "cat: /etc/shadow: Permission denied\n")]
    [InlineData("cd /root", "bash: cd: /root: Permission denied\n")]
    [InlineData("sed 's/a' f", "sed: -e expression #1, char 3: unterminated `s' command\n")]
    [InlineData("chmod 999 f", "chmod: invalid mode: ‘999’\nTry 'chmod --help' for more information.\n")]
    public void Line_RefusesAsUbuntuDoes(string line, string error) => Shell().Run(line).Error.Should().Be(error);

    [Fact]
    public void Passwd_ShowsAnAccountJustMade()
    {
        SimCommands shell = Shell();
        shell.Run("sudo useradd newone").Code.Should().Be(0);
        shell.Run("grep -c '^newone:' /etc/passwd").Output.Should().Be("1\n");
    }
}
