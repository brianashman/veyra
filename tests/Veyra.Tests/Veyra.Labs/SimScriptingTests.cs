using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>Loops, "if", sums, sed blocks, awk, tar, su and apt as typed at the prompt.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimScriptingTests
{
    private static SimCommands Shell()
    {
        SimCommands shell = new(new SimMachine()) { Interactive = false };
        shell.Run("cd /tmp && printf 'alpha 1\\nbeta 2\\nbeta 3\\n' > f && mkdir d && printf 'one\\n' > d/a").Code.Should().Be(0);
        return shell;
    }

    [Theory]
    [InlineData("for i in 1 2; do echo $i; done", "1\n2\n")]
    [InlineData("for i in {1..3}; do echo n$i; done", "n1\nn2\nn3\n")]
    [InlineData("for f in d/*; do cat $f; done", "one\n")]
    [InlineData("for i in $(echo a b); do echo \"<$i>\"; done", "<a>\n<b>\n")]
    [InlineData("if [ -f f ]; then echo file; else echo no; fi", "file\n")]
    [InlineData("if [ -f nope ]; then echo file; elif [ -d d ]; then echo dir; else echo no; fi", "dir\n")]
    [InlineData("for i in 1 2; do if [ $i = 2 ]; then echo two; fi; done; echo end", "two\nend\n")]
    [InlineData("echo $((1+2*3))", "7\n")]
    [InlineData("i=4; i=$((i+1)); echo $i $(( (i - 1) / 2 ))", "5 2\n")]
    [InlineData("sed -n '/beta/{p}' f", "beta 2\nbeta 3\n")]
    [InlineData("sed '/beta/{s/b/B/;s/a$/A/}' f", "alpha 1\nBeta 2\nBeta 3\n")]
    [InlineData("awk '{n++} END {print n}' f", "3\n")]
    [InlineData("awk '{s += $2} END {print \"sum\", s}' f", "sum 6\n")]
    [InlineData("awk '{c[$1]++} END {for (k in c) print k, c[k]}' f", "alpha 1\nbeta 2\n")]
    [InlineData("awk '$2 > 1 && $1 ~ /bet/ {print $2}' f", "2\n3\n")]
    [InlineData("awk 'NR==1 {printf \"%-6s|%03d\\n\", $1, $2}' f", "alpha |001\n")]
    [InlineData("awk -v want=beta '$1 == want {print NR \":\" $0}' f", "2:beta 2\n3:beta 3\n")]
    [InlineData("awk 'BEGIN {OFS=\"-\"} {print $1, $2; next} {print \"never\"}' f", "alpha-1\nbeta-2\nbeta-3\n")]
    [InlineData("tar -czf a.tgz d && tar -tzf a.tgz", "d/\nd/a\n")]
    [InlineData("tar cf a.tar f && rm f && tar xvf a.tar && head -1 f", "f\nalpha 1\n")]
    [InlineData("tar -czf a.tgz d && mkdir out && tar -xzf a.tgz -C out && cat out/d/a", "one\n")]
    [InlineData("sudo su - student -c whoami", "student\n")]
    public void Line_PrintsWhatUbuntuPrints(string line, string expected)
    {
        SimCommands.Result result = Shell().Run(line);
        result.Error.Should().BeEmpty();
        result.Output.Should().Be(expected);
    }

    [Theory]
    [InlineData("for i in 1 2; do echo $i", "bash: syntax error: unexpected end of file (missing \"done\")\n")]
    [InlineData("then echo", "bash: syntax error near \"then\"\n")]
    [InlineData("echo $((1/0))", "bash: 1/0: division by 0\n")]
    [InlineData("su nobody9", "su: user nobody9 does not exist or the user entry does not contain all the required fields\n")]
    [InlineData("tar -xf nope.tar", "tar: nope.tar: Cannot open: No such file or directory\ntar: Error is not recoverable: exiting now\n")]
    [InlineData("sudo apt install nginx", "E: The simulated server has no network and no package lists, so it cannot install. A lab VM can.\n")]
    public void Line_SaysWhatIsWrong(string line, string error) => Shell().Run(line).Error.Should().Be(error);
}
