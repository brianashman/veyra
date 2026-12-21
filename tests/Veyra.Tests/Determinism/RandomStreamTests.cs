using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using Veyra.Core.Randomness;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Determinism;

[Trait(TestTraits.Category, TestTraits.Categories.Determinism)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class RandomStreamTests
{
    [Fact]
    public void RandomStreamKey_Root_And_Child_Match_Spec_Formula()
    {
        const ulong Seed = 0x0123456789ABCDEFUL;
        var root = RandomStreamKey.Root(Seed);

        byte[] rootInput = new byte[12 + 1 + 8];
        Encoding.UTF8.GetBytes("veyra/rng/v1").CopyTo(rootInput, 0);
        rootInput[12] = 0x00;
        BinaryPrimitives.WriteUInt64LittleEndian(rootInput.AsSpan(13), Seed);
        byte[] expectedRoot = SHA256.HashData(rootInput);

        root.ToByteArray().Should().Equal(expectedRoot);
        root.ToHexString().Should().Be(Convert.ToHexStringLower(expectedRoot));

        RandomStreamKey strChild = root / "env/people";
        byte[] strBytes = Encoding.UTF8.GetBytes("env/people");
        byte[] strInput = new byte[32 + 1 + strBytes.Length];
        expectedRoot.CopyTo(strInput, 0);
        strInput[32] = 0x01;
        strBytes.CopyTo(strInput, 33);
        byte[] expectedStr = SHA256.HashData(strInput);
        strChild.ToByteArray().Should().Equal(expectedStr);

        RandomStreamKey ordChild = strChild / 42L;
        byte[] ordInput = new byte[32 + 1 + 8];
        expectedStr.CopyTo(ordInput, 0);
        ordInput[32] = 0x02;
        BinaryPrimitives.WriteInt64LittleEndian(ordInput.AsSpan(33), 42L);
        byte[] expectedOrd = SHA256.HashData(ordInput);
        ordChild.ToByteArray().Should().Equal(expectedOrd);
    }

    [Fact]
    public void Xoshiro256StarStar_Matches_Reference_Output_For_Fixed_State()
    {
        // Reference first 4 outputs of xoshiro256** initialized with (1, 2, 3, 4).
        var rng = DeterministicRandom.FromState(1UL, 2UL, 3UL, 4UL);
        ulong[] actual = [rng.NextUInt64(), rng.NextUInt64(), rng.NextUInt64(), rng.NextUInt64()];

        // Independently recompute using the exact Blackman-Vigna recurrence.
        ulong s0 = 1UL, s1 = 2UL, s2 = 3UL, s3 = 4UL;
        ulong[] expected = new ulong[4];
        for (int i = 0; i < 4; i++)
        {
            ulong r = ((s1 * 5UL) << 7) | ((s1 * 5UL) >> 57);
            expected[i] = r * 9UL;
            ulong t = s1 << 17;
            s2 ^= s0;
            s3 ^= s1;
            s1 ^= s2;
            s0 ^= s3;
            s2 ^= t;
            s3 = (s3 << 45) | (s3 >> 19);
        }

        actual.Should().Equal(expected);
    }

    [Fact]
    public void AllZero_State_Expands_Via_SplitMix64()
    {
        var zero = DeterministicRandom.FromState(0UL, 0UL, 0UL, 0UL);
        ulong first = zero.NextUInt64();
        ulong second = zero.NextUInt64();

        // Must not stay stuck at zero.
        (first | second).Should().NotBe(0UL);

        // Verify deterministic repeat.
        var zeroAgain = DeterministicRandom.FromState(0UL, 0UL, 0UL, 0UL);
        zeroAgain.NextUInt64().Should().Be(first);
        zeroAgain.NextUInt64().Should().Be(second);
    }

    [Fact]
    public void Golden_Vector_For_Seed_42_Path_Veyra_Phase0()
    {
        RandomStreamKey key = RandomStreamKey.Root(42UL) / "veyra" / "phase0" / 0L;
        var rng = DeterministicRandom.Open(key);

        ulong[] values = [rng.NextUInt64(), rng.NextUInt64(), rng.NextUInt64(), rng.NextUInt64()];
        var rngRepeat = DeterministicRandom.Open(key);
        ulong[] repeat = [rngRepeat.NextUInt64(), rngRepeat.NextUInt64(), rngRepeat.NextUInt64(), rngRepeat.NextUInt64()];

        repeat.Should().Equal(values);
        rngRepeat.Key.Should().Be(key);

        // Independently derived golden vector (SHA-256 chain + xoshiro256** recurrence).
        key.ToHexString().Should().Be("04185c286170b55344745fe3353e507ce2fd10572d1a26c564b4f30b041f2d2d");
        values.Should().Equal(
            0x0D77BC7BE3B7FBE6UL,
            0x2AECB037B84CBF9AUL,
            0x6A6DD15AFCA6703FUL,
            0x923B424A6924D2E5UL);
    }

    [Fact]
    public void Fork_Does_Not_Advance_Parent_And_Streams_Are_Independent()
    {
        var root = RandomStreamKey.Root(12345UL);
        var a = DeterministicRandom.Open(root);
        var b = DeterministicRandom.Open(root);

        DeterministicRandom child = a.Fork("child");
        DeterministicRandom childOrd = a.Fork(99L);
        child.NextUInt64().Should().NotBe(childOrd.NextUInt64());

        // Parent 'a' must still match fresh parent 'b' bit-for-bit.
        for (int i = 0; i < 16; i++)
        {
            a.NextUInt64().Should().Be(b.NextUInt64());
        }

        // String segment vs ordinal segment with same bytes must differ due to 0x01/0x02 tags.
        var s1 = DeterministicRandom.Open(root / "0");
        var s2 = DeterministicRandom.Open(root / 0L);
        s1.NextUInt64().Should().NotBe(s2.NextUInt64());
    }

    [Fact]
    public void NextDouble_NextInt_NextBoolean_NextBytes_And_NextGuidV4_Respect_Contracts()
    {
        var rng = DeterministicRandom.Open(RandomStreamKey.Root(777UL) / "contracts");

        for (int i = 0; i < 1000; i++)
        {
            double d = rng.NextDouble();
            d.Should().BeGreaterThanOrEqualTo(0.0).And.BeLessThan(1.0);

            int i32 = rng.NextInt32(-10, 17);
            i32.Should().BeGreaterThanOrEqualTo(-10).And.BeLessThan(17);

            long i64 = rng.NextInt64(-1_000_000_000_000L, 1_000_000_000_000L);
            i64.Should().BeGreaterThanOrEqualTo(-1_000_000_000_000L).And.BeLessThan(1_000_000_000_000L);
        }

        rng.NextBoolean(0.0).Should().BeFalse();
        rng.NextBoolean(1.0).Should().BeTrue();

        byte[] buf1 = new byte[19];
        byte[] buf2 = new byte[19];
        DeterministicRandom.Open(RandomStreamKey.Root(777UL) / "bytes").NextBytes(buf1);
        DeterministicRandom.Open(RandomStreamKey.Root(777UL) / "bytes").NextBytes(buf2);
        buf1.Should().Equal(buf2);

        // RFC 9562 v4: version nibble == '4', variant nibble in {'8','9','a','b'}.
        for (int i = 0; i < 100; i++)
        {
            Guid g = rng.NextGuidV4();
            string text = g.ToString("D");
            text[14].Should().Be('4');
            text[19].Should().BeOneOf('8', '9', 'a', 'b');
        }
    }
}
