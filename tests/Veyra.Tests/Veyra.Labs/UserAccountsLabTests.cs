using System.Threading.Tasks;
using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

public sealed class UserAccountsLabTests
{
    [Theory]
    [InlineData("set_user_locked", "locked", "true", "user_unlocked", "sudo passwd -u labuser")]
    [InlineData("set_user_expired", "expired", "true", "user_not_expired", "sudo chage -E -1 labuser")]
    [InlineData("set_user_shell", "shell", "/usr/sbin/nologin", "user_shell_bash", "sudo usermod -s /bin/bash labuser")]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public async Task Fault_FailsCondition_ThenFixPasses(string op, string argKey, string argValue, string conditionType, string fixCommand)
    {
        var lab = new SimulatedLab();
        lab.Machine.Apply(new StepSpec
        {
            Op = OperationCatalog.InstallLabUser,
            Args = { ["user"] = LabUser.Name, ["group"] = LabUser.Group },
        });
        lab.Machine.Apply(new StepSpec
        {
            Op = op,
            Args = { ["user"] = LabUser.Name, [argKey] = argValue },
        });

        CheckProbe probe = CheckCatalog.Probe(new ConditionSpec
        {
            Type = conditionType,
            Args = { ["user"] = LabUser.Name, ["group"] = LabUser.Group },
        });

        string[] before = await lab.RunChecksAsync([probe.Command], TestContext.Current.CancellationToken);
        before.Should().ContainSingle();
        probe.Passes(before[0]).Should().BeFalse();

        new SimCommands(lab.Machine).Run(fixCommand, "root");

        string[] after = await lab.RunChecksAsync([probe.Command], TestContext.Current.CancellationToken);
        after.Should().ContainSingle();
        probe.Passes(after[0]).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public async Task RemovedFromGroup_FailsCondition_ThenUsermodFixes()
    {
        var lab = new SimulatedLab();
        lab.Machine.Apply(new StepSpec
        {
            Op = OperationCatalog.InstallLabUser,
            Args = { ["user"] = LabUser.Name, ["group"] = LabUser.Group },
        });
        lab.Machine.Apply(new StepSpec
        {
            Op = OperationCatalog.SetLabUserGroup,
            Args = { ["user"] = LabUser.Name, ["group"] = LabUser.Group, ["member"] = "false" },
        });

        CheckProbe probe = CheckCatalog.Probe(new ConditionSpec
        {
            Type = "lab_user_in_group",
            Args = { ["user"] = LabUser.Name, ["group"] = LabUser.Group },
        });

        string[] before = await lab.RunChecksAsync([probe.Command], TestContext.Current.CancellationToken);
        before.Should().ContainSingle();
        probe.Passes(before[0]).Should().BeFalse();

        new SimCommands(lab.Machine).Run("sudo usermod -aG labops labuser", "root");

        string[] after = await lab.RunChecksAsync([probe.Command], TestContext.Current.CancellationToken);
        after.Should().ContainSingle();
        probe.Passes(after[0]).Should().BeTrue();
    }
}
