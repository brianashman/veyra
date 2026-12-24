using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests.Labs;

[Trait("Category", "Labs")]
[Trait("Speed", "Fast")]
public sealed class SimGetentTests
{
    [Theory]
    [InlineData("getent group", "sudo:x:27:")]
    [InlineData("getent group", "student:x:1000:")]
    [InlineData("getent passwd", "root:x:0:0::")]
    [InlineData("getent hosts", "127.0.0.1       localhost")]
    [InlineData("getent group | grep student", "student")]
    public void Getent_WithNoName_ListsEverything(string line, string expected)
    {
        SimCommands.Result result = new SimCommands(new SimMachine()) { Interactive = false }.Run(line);
        result.Code.Should().Be(0);
        result.Output.Should().Contain(expected);
    }

    [Fact]
    public void Getent_PrintsWhatItFindsAndAnswersTwoForTheRest()
    {
        SimCommands.Result result = new SimCommands(new SimMachine()).Run("getent group student nothing");
        result.Code.Should().Be(2);
        result.Output.Should().StartWith("student:x:1000:");
    }
}
