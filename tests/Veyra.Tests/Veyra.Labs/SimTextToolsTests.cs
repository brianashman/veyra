using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>grep, find and the text tools, compared line for line with GNU on Ubuntu.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimTextToolsTests
{
    private static SimCommands Shell()
    {
        SimCommands shell = new(new SimMachine()) { Interactive = false };
        shell.Run("mkdir -p w/d && cd w && printf 'alpha 1\\nBeta 22\\ngamma.x\\n(paren)\\na+b\\n' > f && printf 'alpha in d\\n' > d/g");
        shell.Run("printf 'b 2\\na 10\\nc 1\\na 10\\n\\nB 3\\n' > s && printf 'root:x:0:0:root:/root:/bin/bash\\nstudent:x:1000:1000::/home/student:/bin/bash\\n' > p");
        return shell;
    }

    [Theory]
    [InlineData("grep a.x f", "gamma.x\n")]
    [InlineData("grep 'a+b' f", "a+b\n")]
    [InlineData("grep -E 'a+b' f", "")]
    [InlineData("grep -F 'a.x' f", "gamma.x\n")]
    [InlineData("grep -c a f", "5\n")]
    [InlineData("grep -n -i beta f", "2:Beta 22\n")]
    [InlineData("grep -w alpha f d/g", "f:alpha 1\nd/g:alpha in d\n")]
    [InlineData("grep -rn alpha d", "d/g:1:alpha in d\n")]
    [InlineData("grep -o '[0-9]\\+' f", "1\n22\n")]
    [InlineData("grep -x 'Beta 22' f", "Beta 22\n")]
    [InlineData("grep -E '[[:digit:]]{2}' f", "Beta 22\n")]
    [InlineData("grep -A1 Beta f", "Beta 22\ngamma.x\n")]
    [InlineData("grep -e alpha -e Beta f", "alpha 1\nBeta 22\n")]
    [InlineData("grep -L alpha f d/g", "")]
    [InlineData("cat f | grep -v alpha | grep -c a", "4\n")]
    public void Grep_reads_basic_and_extended_patterns_as_gnu_grep_does(string line, string output) => Shell().Run(line).Output.Should().Be(output);

    [Theory]
    [InlineData("grep '\\(par' f", 2, "grep: Unmatched ( or \\(\n")]
    [InlineData("grep alpha d", 2, "grep: d: Is a directory\n")]
    [InlineData("grep -Q x f", 2, "grep: invalid option -- 'Q'\nUsage: grep [OPTION]... PATTERNS [FILE]...\nTry 'grep --help' for more information.\n")]
    [InlineData("grep", 2, "Usage: grep [OPTION]... PATTERNS [FILE]...\nTry 'grep --help' for more information.\n")]
    [InlineData("grep -s alpha nope", 2, "")]
    [InlineData("grep -q alpha nope f", 0, "grep: nope: No such file or directory\n")]
    public void Grep_fails_and_exits_as_gnu_grep_does(string line, int code, string error)
    {
        SimCommands.Result result = Shell().Run(line);
        result.Code.Should().Be(code);
        result.Error.Should().Be(error);
    }

    [Fact]
    public void Find_reads_its_expression_left_to_right_with_and_or_and_not()
    {
        SimCommands shell = Shell();
        shell.Run("find d").Output.Should().Be("d\nd/g\n");
        shell.Run("find . -name 'g' -o -name f").Output.Should().Be("./d/g\n./f\n");
        shell.Run("find . -type f ! -name f").Output.Should().Be("./d/g\n./p\n./s\n");
        shell.Run("find . -maxdepth 1 -type d").Output.Should().Be(".\n./d\n");
        shell.Run("find . -size +0 -type f -name '?'").Output.Should().Be("./d/g\n./f\n./p\n./s\n");
        shell.Run("find d -exec echo found {} \\;").Output.Should().Be("found d\nfound d/g\n");
        shell.Run("find d -type f -exec cat {} +").Output.Should().Be("alpha in d\n");
        shell.Run("find d -name d -delete").Error.Should().Be("find: cannot delete ‘d’: Directory not empty\n");
        shell.Run("find d -delete; ls d").Code.Should().Be(2);
    }

    [Fact]
    public void Find_delete_empties_a_mount_point_but_cannot_remove_it()
    {
        // As on Ubuntu: the files go, then the mount point itself is busy.
        // The shop's filesystem is there when the machine has the shop's script, as df sees it.
        SimMachine machine = new();
        machine.Files[Sessions.Script] = new SimFile();
        SimCommands shell = new(machine) { Interactive = false };
        shell.Run("sudo mkdir -p /var/lib/shop/sessions && sudo touch /var/lib/shop/sessions/a /var/lib/shop/settings.ini").Code.Should().Be(0);
        SimCommands.Result result = shell.Run("sudo find /var/lib/shop -delete");
        result.Code.Should().Be(1);
        result.Error.Should().Be("find: cannot delete ‘/var/lib/shop’: Device or resource busy\n");
        SimCommands.Result left = shell.Run("sudo ls -A /var/lib/shop");
        left.Code.Should().Be(0);
        left.Output.Should().BeEmpty();
        shell.Run("sudo touch /var/lib/shop/x && sudo find /var/lib/shop -mindepth 1 -delete").Code.Should().Be(0);
    }

    [Theory]
    [InlineData("find nope", "find: ‘nope’: No such file or directory\n")]
    [InlineData("find . -foo", "find: unknown predicate `-foo'\n")]
    [InlineData("find . -name", "find: missing argument to `-name'\n")]
    [InlineData("find . -name f x", "find: paths must precede expression: `x'\n")]
    [InlineData("find . -maxdepth x", "find: Expected a positive decimal integer argument to -maxdepth, but got ‘x’\n")]
    [InlineData("find . -type q", "find: Unknown argument to -type: q\n")]
    [InlineData("find . -user nobodyx", "find: ‘nobodyx’ is not the name of a known user\n")]
    [InlineData("find . -perm 9", "find: invalid mode ‘9’\n")]
    [InlineData("find . -exec echo", "find: missing argument to `-exec'\n")]
    public void Find_refuses_as_gnu_find_does(string line, string error)
    {
        SimCommands.Result result = Shell().Run(line);
        result.Code.Should().Be(1);
        result.Error.Should().Be(error);
    }

    [Theory]
    [InlineData("sort -k2,2n -k1 s", "\nc 1\nb 2\nB 3\na 10\na 10\n")]
    [InlineData("sort -t: -k3 -n p", "root:x:0:0:root:/root:/bin/bash\nstudent:x:1000:1000::/home/student:/bin/bash\n")]
    [InlineData("sort -u s", "\nB 3\na 10\nb 2\nc 1\n")]
    [InlineData("sort s | uniq -c", "      1 \n      1 B 3\n      2 a 10\n      1 b 2\n      1 c 1\n")]
    [InlineData("cut -d: -f1,7 p", "root:/bin/bash\nstudent:/bin/bash\n")]
    [InlineData("echo hello | tr a-z A-Z", "HELLO\n")]
    [InlineData("echo 'a  b   c' | tr -s ' '", "a b c\n")]
    [InlineData("awk -F: '$3 >= 1000 {print $1}' p", "student\n")]
    [InlineData("awk 'END {print NR}' s", "6\n")]
    [InlineData("awk 'BEGIN {print \"x\"}'", "x\n")]
    [InlineData("wc -l f d/g", " 5 f\n 1 d/g\n 6 total\n")]
    [InlineData("head -n 2 f", "alpha 1\nBeta 22\n")]
    [InlineData("tail -n +4 f", "(paren)\na+b\n")]
    [InlineData("head -1 f d/g", "==> f <==\nalpha 1\n\n==> d/g <==\nalpha in d\n")]
    [InlineData("cat -n d/g", "     1\talpha in d\n")]
    public void Text_tools_print_what_coreutils_and_awk_print(string line, string output) => Shell().Run(line).Output.Should().Be(output);

    [Theory]
    [InlineData("head -n x f", "head: invalid number of lines: ‘x’\n")]
    [InlineData("head nope", "head: cannot open 'nope' for reading: No such file or directory\n")]
    [InlineData("cut", "cut: you must specify a list of bytes, characters, or fields\nTry 'cut --help' for more information.\n")]
    [InlineData("sort -t ab s", "sort: multi-character tab ‘ab’\n")]
    [InlineData("cat -x", "cat: invalid option -- 'x'\nTry 'cat --help' for more information.\n")]
    public void Text_tools_fail_with_their_own_words(string line, string error) => Shell().Run(line).Error.Should().Be(error);
}
