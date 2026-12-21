using System;
using System.Globalization;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.TestInfrastructure;

[Trait(TestTraits.Category, TestTraits.Categories.Property)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class PropertyTestTests
{
    [Fact]
    public void ForAll_WhenPropertyHolds_CompletesAllIterations()
    {
        int executed = 0;

        PropertyTest.ForAll(
            Gen.Int32Range(-1000, 1000),
            value =>
            {
                executed++;
                return value + 0 == value;
            },
            iterations: 50,
            seed: 12345UL);

        executed.Should().Be(50);
    }

    [Fact]
    public void ForAll_SameSeed_ProducesIdenticalSequenceAndFailure()
    {
        const ulong Seed = 0xDEAD_BEEF_CAFE_BABEUL;

        Action first = () => PropertyTest.ForAll(
            Gen.Int32Range(0, 10_000),
            value => value < 100,
            iterations: 500,
            seed: Seed);

        Action second = () => PropertyTest.ForAll(
            Gen.Int32Range(0, 10_000),
            value => value < 100,
            iterations: 500,
            seed: Seed);

        PropertyTestFailureException ex1 = first.Should().Throw<PropertyTestFailureException>().Which;
        PropertyTestFailureException ex2 = second.Should().Throw<PropertyTestFailureException>().Which;

        ex1.Seed.Should().Be(Seed);
        ex2.Seed.Should().Be(Seed);
        ex1.Iteration.Should().Be(ex2.Iteration);
        ex1.OriginalInput.Should().Be(ex2.OriginalInput);
        ex1.ShrunkInput.Should().Be("100");
        ex2.ShrunkInput.Should().Be("100");
        ex1.Message.Should().Contain("0xDEADBEEFCAFEBABE");
        ex1.Message.Should().Contain($"Iteration: {ex1.Iteration}");
        ex1.Message.Should().Contain($"Original input: {ex1.OriginalInput}");
        ex1.Message.Should().Contain("Shrunk input: 100");
    }

    [Fact]
    public void ForAll_Int64_ShrinksNegativeCounterexampleTowardZero()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.Int64Range(-1_000_000L, 1_000_000L),
            value => value > -25L,
            iterations: 500,
            seed: 42UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        ex.ShrunkInput.Should().Be("-25");
        ex.ShrinkSteps.Should().BeGreaterThan(0);
    }

    [Fact]
    public void ForAll_Double_ShrinksCounterexampleTowardTarget()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.DoubleRange(-1000.0, 1000.0),
            value => value < 10.0,
            iterations: 500,
            seed: 7UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        double shrunkValue = double.Parse(ex.ShrunkInput, CultureInfo.InvariantCulture);
        shrunkValue.Should().BeGreaterThanOrEqualTo(10.0);
        shrunkValue.Should().BeLessThan(12.0);
        ex.ShrinkSteps.Should().BeGreaterThan(0);
    }

    [Fact]
    public void ForAll_AsciiString_ShrinksToMinimalFailingSubstring()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.AsciiString(minLength: 0, maxLength: 40, alphabet: "abc!"),
            value => !value.Contains('!', StringComparison.Ordinal),
            iterations: 200,
            seed: 99UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        ex.ShrunkInput.Should().Be("\"!\"");
    }

    [Fact]
    public void ForAll_List_ShrinksToSingleFailingElement()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.List(Gen.Int32Range(0, 100), minLength: 0, maxLength: 20),
            list =>
            {
                foreach (int item in list)
                {
                    if (item >= 50)
                    {
                        return false;
                    }
                }

                return true;
            },
            iterations: 200,
            seed: 17UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        ex.ShrunkInput.Should().Be("[50]");
    }

    [Fact]
    public void ForAll_ByteArray_ShrinksToSingleNonZeroByte()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.ByteArray(minLength: 1, maxLength: 32),
            bytes => bytes.Length == 0 || bytes[0] < 100,
            iterations: 200,
            seed: 23UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        ex.ShrunkInput.Should().StartWith("byte[1] { ");
    }

    [Fact]
    public void ForAll_ActionOverload_CapturesExceptionAndShrinks()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.Int32Range(0, 1000),
            value =>
            {
                if (value >= 33)
                {
                    throw new InvalidOperationException("boom");
                }
            },
            iterations: 200,
            seed: 55UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        ex.ShrunkInput.Should().Be("33");
        ex.InnerException.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("boom");
        ex.Message.Should().Contain("boom");
    }

    [Fact]
    public void ForAll_CombinePair_ShrinksBothElements()
    {
        Action act = () => PropertyTest.ForAll(
            Gen.Int32Range(0, 500),
            Gen.Int32Range(0, 500),
            (a, b) => a + b < 80,
            iterations: 500,
            seed: 31UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        string[] parts = ex.ShrunkInput.Trim('(', ')').Split(", ");
        int shrunkA = int.Parse(parts[0], CultureInfo.InvariantCulture);
        int shrunkB = int.Parse(parts[1], CultureInfo.InvariantCulture);
        (shrunkA + shrunkB).Should().Be(80);
        ex.ShrinkSteps.Should().BeGreaterThan(0);
    }

    [Fact]
    public void GenWhere_FiltersBothSamplesAndShrinks()
    {
        Gen<int> evens = Gen.Int32Range(0, 200).Where(static x => x % 2 == 0);

        Action act = () => PropertyTest.ForAll(
            evens,
            value =>
            {
                (value % 2).Should().Be(0);
                return value < 50;
            },
            iterations: 200,
            seed: 19UL);

        PropertyTestFailureException ex = act.Should().Throw<PropertyTestFailureException>().Which;
        ex.ShrunkInput.Should().Be("50");
    }
}
