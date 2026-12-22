using System.Threading.Tasks;
using AwesomeAssertions;
using Veyra.Labs.Environments;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

public sealed class SimulatedLabTests
{
    [Fact]
    [Trait("Category", "Labs")]
    [Trait("Speed", "Fast")]
    public async Task InstallLabService_AndStop_TogglesServiceActiveProbe()
    {
        var lab = new SimulatedLab();
        lab.Machine.Apply(new StepSpec
        {
            Op = "install_lab_service",
            Args = { ["port"] = "8080" },
        });

        CheckProbe probe = CheckCatalog.Probe(new ConditionSpec { Type = "service_active" });
        string[] initial = await lab.RunChecksAsync([probe.Command], TestContext.Current.CancellationToken);
        initial.Should().ContainSingle();
        probe.Passes(initial[0]).Should().BeTrue();

        lab.Machine.Apply(new StepSpec
        {
            Op = "set_service_state",
            Args = { ["running"] = "false", ["enabled"] = "true" },
        });

        string[] stopped = await lab.RunChecksAsync([probe.Command], TestContext.Current.CancellationToken);
        stopped.Should().ContainSingle();
        probe.Passes(stopped[0]).Should().BeFalse();
    }
}
