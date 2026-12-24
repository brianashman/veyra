using AwesomeAssertions;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests;

public sealed class SimSortKeyTests
{
    private static string Sort(string input, string options) =>
        new SimCommands(new SimMachine()) { Interactive = false }.Run($"printf '{input}' | sort {options}").Output;

    // The expected orders are GNU sort's.
    [Theory]
    [InlineData(@"a:x9\nb:y1\n", "-t: -k2.2", "b:y1\na:x9\n")]
    [InlineData(@"a:x9\nb:y1\n", "-t: -k2", "a:x9\nb:y1\n")]
    [InlineData(@"ab2\nab1\naa3\n", "-k1.3,1.3", "ab1\nab2\naa3\n")]
    [InlineData(@"one 10.0.0.9\ntwo 10.0.0.10\n", "-k2.8n", "two 10.0.0.10\none 10.0.0.9\n")]
    [InlineData(@"x  b1\ny a2\n", "-k2.2b", "x  b1\ny a2\n")]
    [InlineData(@"b\na\n", "-k3.2", "a\nb\n")]
    public void A_key_can_start_part_way_into_a_field(string input, string options, string expected) =>
        Sort(input, options).Should().Be(expected);
}

public sealed class SimGrepOnlyTests
{
    // The expected output is GNU grep's.
    [Theory]
    [InlineData("ab", "-oE 'a|ab'", "ab\n")]
    [InlineData("abab abc", "-oE 'ab|abc'", "ab\nab\nabc\n")]
    [InlineData("ab abc", "-oE '(a|ab)$'", "")]
    [InlineData("foobar", "-o -e foo -e foobar", "foobar\n")]
    [InlineData("10.0.1.2 up", @"-oE '[0-9.]+'", "10.0.1.2\n")]
    public void Only_matching_prints_the_longest_match(string line, string options, string expected) =>
        new SimCommands(new SimMachine()) { Interactive = false }.Run($"echo '{line}' | grep {options}").Output.Should().Be(expected);
}
