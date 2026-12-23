using Xunit;
using Veyra.Labs.Simulated;

namespace Veyra.Tests.Labs;

public sealed class ShellPatternTests
{
    private static SimCommands Shell() => new(new SimulatedLab().Machine);

    [Fact]
    public void Patterns_expand_unless_quoted_and_rm_r_takes_a_folder()
    {
        SimCommands shell = Shell();
        shell.Run("sudo mkdir -p /srv/try/deep && sudo touch /srv/try/a.txt /srv/try/b.txt /srv/try/.kept /srv/try/deep/c.txt");

        Assert.Contains("/srv/try/*.txt", shell.Run("echo '/srv/try/*.txt'").Output);
        Assert.Contains("/srv/try/a.txt /srv/try/b.txt", shell.Run("echo /srv/try/*.txt").Output);
        Assert.Equal(0, shell.Run("sudo chmod 600 /srv/try/*.txt").Code);

        Assert.NotEqual(0, shell.Run("sudo rm /srv/try/deep").Code);
        Assert.NotEqual(0, shell.Run("rm -rf /srv/try/deep").Code); // the learner may not change root's folder
        Assert.Equal(0, shell.Run("sudo rm -rf /srv/try/*").Code);
        Assert.Equal(".kept", shell.Run("sudo ls -A /srv/try").Output.Trim());
    }
}
