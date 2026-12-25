using System.Linq;
using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests;

public class SimDeepInputTests
{
    private static SimCommands.Result Run(string line) => new SimCommands(new SimMachine()) { Interactive = false }.Run(line);

    // Running out of stack cannot be caught, and would close the whole app.
    [Fact]
    public void A_sum_nested_thousands_deep_is_refused_and_the_shell_goes_on()
    {
        string open = new string('(', 5000);
        string close = new string(')', 5000);
        Run($"echo $(({open}1{close}))").Code.Should().NotBe(0);
        Run($"echo $(({new string('!', 5000)}1))").Code.Should().NotBe(0);
        Run($"echo x | awk '{{ print {new string('!', 100_000)}1 }}'").Code.Should().NotBe(0);
        Run($"echo x | awk '{{ print {new string('$', 100_000)}1 }}'").Code.Should().NotBe(0);
        Run("echo $((((2+3))*4))").Output.Should().Be("20\n");
    }

    [Fact]
    public void Braces_side_by_side_do_not_fill_the_memory()
    {
        string words = string.Concat(Enumerable.Repeat("{a,b}", 40));
        Run($"for x in {words}; do echo $x; done").Code.Should().NotBe(0);
    }
}
