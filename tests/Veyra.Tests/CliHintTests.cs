using System;
using Veyra.Cli;
using Xunit;

namespace Veyra.Tests;

public sealed class CliHintTests
{
    [Fact]
    public void A_scenario_without_its_option_is_pointed_out()
    {
        Assert.Contains("--scenario rdp-password-spray", Program.Suggest(["generate", "rdp-password-spray"]), StringComparison.Ordinal);
        Assert.Null(Program.Suggest(["generate", "--scenario", "rdp-password-spray", "--dys", "2"]));
        Assert.Null(Program.Suggest(["generate", "nosuch"]));
    }

    [Theory]
    [InlineData("generat", "veyra generate")]
    [InlineData("valdiate", "veyra validate")]
    public void A_misspelled_command_is_pointed_out(string typed, string meant) =>
        Assert.Contains(meant, Program.Suggest([typed], ["generate", "validate", "runs"]), StringComparison.Ordinal);

    [Theory]
    [InlineData("rdp", "rdp-password-spray")]
    [InlineData("rdp-pasword-spray", "rdp-password-spray")]
    [InlineData("zz", null)]
    public void The_nearest_name_is_found_only_when_it_is_near(string typed, string? expected) =>
        Assert.Equal(expected, Closest.To(typed, ["admin-discovery", "rdp-password-spray"]));

    [Fact]
    public void Parse_errors_do_not_name_dotnet_types() =>
        Assert.Equal("Cannot parse argument '-1' for option '--seed'. It needs a whole number, 0 or more.",
            Program.Readable("Cannot parse argument '-1' for option '--seed' as expected type 'System.Nullable`1[System.UInt64]'."));
}
