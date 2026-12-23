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

    [Fact]
    public void Parse_errors_do_not_name_dotnet_types() =>
        Assert.Equal("Cannot parse argument '-1' for option '--seed'. It needs a whole number, 0 or more.",
            Program.Readable("Cannot parse argument '-1' for option '--seed' as expected type 'System.Nullable`1[System.UInt64]'."));
}
