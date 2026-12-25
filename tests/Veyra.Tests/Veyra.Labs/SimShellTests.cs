using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

/// <summary>What the simulated bash does around a command, and the everyday file commands, as Ubuntu prints them.</summary>
[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimShellTests
{
    private static SimCommands Shell(bool interactive = false)
    {
        SimCommands shell = new(new SimMachine()) { Interactive = interactive };
        shell.Run("mkdir -p w/d/sub && cd w && printf 'hi\\n' > f && touch d/a.txt d/b.txt d/.hidden");
        return shell;
    }

    [Fact]
    public void Variables_and_status_are_filled_in_unless_single_quoted()
    {
        SimCommands shell = Shell();
        shell.Run("echo $USER ~ \"$HOME\" '$HOME' ${HOME}/x $NOTSET.").Output.Should().Be("student /home/student /home/student $HOME /home/student/x .\n");
        shell.Run("false; echo $?").Output.Should().Be("1\n");
        shell.Run("ls nope; echo $?").Output.Should().Be("2\n");
        shell.Run("sudo no-such-command; echo $?").Output.Should().Be("127\n");
    }

    [Theory]
    [InlineData("true && echo yes || echo no", "yes\n")]
    [InlineData("false && echo yes || echo no", "no\n")]
    [InlineData("false || false || echo last", "last\n")]
    public void Lists_run_left_to_right(string line, string output) => Shell().Run(line).Output.Should().Be(output);

    [Theory]
    [InlineData("echo a | | b", "bash: syntax error near unexpected token `|'\n")]
    [InlineData("echo a >", "bash: syntax error near unexpected token `newline'\n")]
    [InlineData("echo a ;; b", "bash: syntax error near unexpected token `;;'\n")]
    [InlineData(";", "bash: syntax error near unexpected token `;'\n")]
    [InlineData("echo a &&", "bash: syntax error: unexpected end of file\n")]
    public void A_badly_formed_line_is_refused_as_bash_does(string line, string error)
    {
        SimCommands.Result result = Shell().Run(line);
        result.Code.Should().Be(2);
        result.Error.Should().Be(error);
    }

    [Fact]
    public void Redirections_send_each_stream_where_bash_would()
    {
        SimCommands shell = Shell();
        shell.Run("ls nope 2> err; cat err").Output.Should().Be("ls: cannot access 'nope': No such file or directory\n");
        // ls reports a missing name before it lists the others, as GNU ls does.
        shell.Run("ls f nope > both 2>&1; cat both").Output.Should().Be("ls: cannot access 'nope': No such file or directory\nf\n");
        shell.Run("ls nope &> all; cat all").Output.Should().Contain("No such file");
        shell.Run("ls nope 2>&1 | wc -l").Output.Should().Be("1\n");
        shell.Run("ls nope 2>/dev/null").Error.Should().BeEmpty();
        shell.Run("cat < f").Output.Should().Be("hi\n");
        shell.Run("cat < nope").Error.Should().Be("bash: nope: No such file or directory\n");
        shell.Run("echo more >> f; cat f").Output.Should().Be("hi\nmore\n");
        shell.Run("echo x > /nope/y").Error.Should().Be("bash: /nope/y: No such file or directory\n");
        // The shell opens the file as the learner, so sudo does not help it.
        shell.Run("sudo echo x > /etc/x").Error.Should().Be("bash: /etc/x: Permission denied\n");
    }

    [Fact]
    public void Patterns_match_names_at_any_depth_and_hidden_ones_only_by_a_dot()
    {
        SimCommands shell = Shell();
        shell.Run("echo d/*.txt").Output.Should().Be("d/a.txt d/b.txt\n");
        shell.Run("echo d/?.txt").Output.Should().Be("d/a.txt d/b.txt\n");
        shell.Run("echo */*.txt").Output.Should().Be("d/a.txt d/b.txt\n");
        shell.Run("echo d/.h*").Output.Should().Be("d/.hidden\n");
        shell.Run("echo \"d/*.txt\" nomatch*").Output.Should().Be("d/*.txt nomatch*\n");
    }

    [Fact]
    public void Ls_hides_dot_files_and_writes_one_name_a_line_into_a_pipe()
    {
        Shell().Run("ls d").Output.Should().Be("a.txt\nb.txt\nsub\n");
        Shell().Run("ls -A d").Output.Should().Be(".hidden\na.txt\nb.txt\nsub\n");
        Shell().Run("ls -a d").Output.Should().StartWith(".\n..\n.hidden\n");
        Shell(interactive: true).Run("ls d").Output.Should().Be("a.txt  b.txt  sub\n");
        Shell(interactive: true).Run("ls d | wc -l").Output.Should().Be("3\n");
        Shell().Run("ls f nope d").Output.Should().Be("f\n\nd:\na.txt\nb.txt\nsub\n");
        Shell().Run("ls -z").Error.Should().Be("ls: invalid option -- 'z'\nTry 'ls --help' for more information.\n");
        Shell().Run("ls -l d").Output.Should().StartWith("total 4\n-rw-r--r-- 1 student student    0 ");
        Shell().Run("ls -ld d").Output.Should().StartWith("drwxr-xr-x 3 student student 4096 ").And.EndWith(" d\n");
    }

    [Fact]
    public void Links_are_followed_for_reading_and_shown_by_ls_readlink_and_file()
    {
        SimCommands shell = Shell();
        shell.Run("ln -s f l && cat l").Output.Should().Be("hi\n");
        shell.Run("ls -l l").Output.Should().StartWith("lrwxrwxrwx 1 student student 1 ").And.EndWith(" l -> f\n");
        shell.Run("ln -s f l").Error.Should().Be("ln: failed to create symbolic link 'l': File exists\n");
        shell.Run("readlink l").Output.Should().Be("f\n");
        shell.Run("ln -s /nope dangling; cat dangling").Error.Should().Be("cat: dangling: No such file or directory\n");
        shell.Run("file f d l dangling nope").Output.Should().Be(
            "f:        ASCII text\nd:        directory\nl:        symbolic link to f\ndangling: broken symbolic link to /nope\nnope:     cannot open `nope' (No such file or directory)\n");
        shell.Run("echo new > l; cat f").Output.Should().Be("new\n");
        shell.Run("ln f hard && echo both >> hard; cat f").Output.Should().Be("new\nboth\n");
        shell.Run("ln d dl").Error.Should().Be("ln: d: hard link not allowed for directory\n");
    }

    [Fact]
    public void A_link_survives_a_restart_of_the_app()
    {
        SimulatedLab lab = new();
        new SimCommands(lab.Machine).Run("sudo ln -s /etc/hosts /srv/hosts");
        SimMachine copy = new();
        copy.Import(lab.Machine.Export());
        new SimCommands(copy).Run("cat /srv/hosts").Output.Should().Contain("localhost");
    }

    [Theory]
    [InlineData("mv", "mv: missing file operand\nTry 'mv --help' for more information.\n")]
    [InlineData("mv f", "mv: missing destination file operand after 'f'\nTry 'mv --help' for more information.\n")]
    [InlineData("mv nope x", "mv: cannot stat 'nope': No such file or directory\n")]
    [InlineData("mv f f", "mv: 'f' and 'f' are the same file\n")]
    [InlineData("mv d d/sub", "mv: cannot move 'd' to a subdirectory of itself, 'd/sub/d'\n")]
    [InlineData("cp", "cp: missing file operand\nTry 'cp --help' for more information.\n")]
    [InlineData("cp d e", "cp: -r not specified; omitting directory 'd'\n")]
    [InlineData("cp nope e", "cp: cannot stat 'nope': No such file or directory\n")]
    [InlineData("rmdir d", "rmdir: failed to remove 'd': Directory not empty\n")]
    [InlineData("rmdir nope", "rmdir: failed to remove 'nope': No such file or directory\n")]
    [InlineData("rm d", "rm: cannot remove 'd': Is a directory\n")]
    [InlineData("rm", "rm: missing operand\nTry 'rm --help' for more information.\n")]
    [InlineData("touch", "touch: missing file operand\nTry 'touch --help' for more information.\n")]
    [InlineData("stat nope", "stat: cannot statx 'nope': No such file or directory\n")]
    [InlineData("cat d", "cat: d: Is a directory\n")]
    [InlineData("cd nope", "bash: cd: nope: No such file or directory\n")]
    [InlineData("cd f", "bash: cd: f: Not a directory\n")]
    [InlineData("basename", "basename: missing operand\nTry 'basename --help' for more information.\n")]
    [InlineData("[ -f f", "bash: [: missing `]'\n")]
    [InlineData("test x -lt 2", "bash: test: x: integer expression expected\n")]
    [InlineData("type nope", "bash: type: nope: not found\n")]
    public void File_commands_fail_with_the_words_coreutils_uses(string line, string error)
    {
        SimCommands.Result result = Shell().Run(line);
        result.Code.Should().NotBe(0);
        result.Error.Should().Be(error);
    }

    [Fact]
    public void Moving_copying_and_removing_folders_takes_what_is_in_them()
    {
        SimCommands shell = Shell();
        shell.Run("cp -r d e && ls e").Output.Should().Be("a.txt\nb.txt\nsub\n");
        shell.Run("mv e moved && ls moved && ls e").Output.Should().Be("a.txt\nb.txt\nsub\n");
        shell.Run("mv f d && ls d").Output.Should().Contain("f\n");
        shell.Run("mkdir -p x/y/z && rmdir -p x/y/z && ls x").Code.Should().Be(2);
    }

    [Theory]
    [InlineData("echo -n a; echo b", "ab\n")]
    [InlineData("echo -e 'a\\tb'", "a\tb\n")]
    [InlineData("echo a -n", "a -n\n")]
    [InlineData("printf '%s\\n' x y", "x\ny\n")]
    [InlineData("printf '%s-%d\\n' a 1 b 2", "a-1\nb-2\n")]
    [InlineData("printf '%5s|%-4s|\\n' ab c", "   ab|c   |\n")]
    [InlineData("printf '%03d %%\\n' 7", "007 %\n")]
    [InlineData("basename /a/b.txt .txt; basename -s .txt a.txt b.txt", "b\na\nb\n")]
    [InlineData("dirname /a/b/ c //", "/a\n.\n/\n")]
    [InlineData("type cd ls", "cd is a shell builtin\nls is /usr/bin/ls\n")]
    [InlineData("cd d && cd - && pwd", "/home/student/w\n/home/student/w\n")]
    [InlineData("test -f f && [ -d d ] && [ ! -e nope ] && [ -z '' ] && test 1 -lt 2 && echo all", "all\n")]
    public void Builtins_print_what_bash_prints(string line, string output) => Shell().Run(line).Output.Should().Be(output);

    [Fact]
    public async System.Threading.Tasks.Task A_check_reads_one_name_a_line_as_a_script_would()
    {
        SimulatedLab lab = new();
        lab.Machine.Apply(new StepSpec { Op = "install_lab_service", Args = { ["port"] = "8080" } });
        string[] outputs = await lab.RunChecksAsync(["ls /opt/veyralab/inventory /etc/veyralab"], TestContext.Current.CancellationToken);
        outputs[0].Should().Contain("server.py\n");
    }
}
