using System;
using System.Collections.Generic;
using System.Text;
using AwesomeAssertions;
using Veyra.Content;
using Veyra.Content.Yaml;
using Veyra.Core.Randomness;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Fuzz;

[Trait(TestTraits.Category, TestTraits.Categories.Fuzz)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class YamlFrontEndFuzzTests
{
    private const ulong DefaultSeed = 0x5645_5952_4159_414DUL; // "VEYRAYAM"

    private static readonly string[] _seedCorpus =
    [
        "apiVersion: veyra/v1\nkind: ContentPack\nmetadata:\n  id: veyra.core\n",
        "items:\n  - alpha\n  - beta\n  - gamma\n",
        "a: {b: {c: [1, 2, 3]}}\n",
        "a: &a [1, 2]\nb: *a\n",
        "base:\n  <<: value\n",
        "tag: !!str hello\n",
        "a: 1\n---\nb: 2\n",
        "dup: 1\ndup: 2\n",
        "line: 1\r\nline: 2\r\n",
    ];

    private static readonly byte[] _alphabet = Encoding.UTF8.GetBytes(
        "abcxyz0123456789 \t\n\r:-[]{},&*!\"'#%<>?|\\\x00");

    [Fact]
    public void RestrictedYamlParser_MutationFuzz_NeverCrashesAndRespectsLimits()
    {
        ContentLimits limits = new()
        {
            MaxYamlFileBytes = 4096,
            MaxDatasetFileBytes = 4096,
            MaxPackUncompressedBytes = 8192,
            MaxArchiveEntries = 100,
            MaxCompressionRatio = 100,
            MaxYamlDepth = 12,
            MaxYamlNodes = 256,
            MaxScalarLengthBytes = 512,
        };

        var rootRng = DeterministicRandom.Open(RandomStreamKey.Root(DefaultSeed));
        const int Iterations = 500;

        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            DeterministicRandom rng = rootRng.Fork(iteration);
            byte[] mutated = GenerateMutatedInput(rng);

            try
            {
                YamlParseResult result = RestrictedYamlParser.Parse(
                    mutated,
                    file: "fuzz.yaml",
                    packId: "fuzz.pack",
                    limits: limits);

                result.Diagnostics.Should().NotBeNull();
                result.MaxDepthObserved.Should().BeLessThanOrEqualTo(limits.MaxYamlDepth + 1);
                result.NodeCount.Should().BeLessThanOrEqualTo(limits.MaxYamlNodes + 1);

                if (result.IsSuccess)
                {
                    result.Root.Should().NotBeNull();
                }
            }
            catch (Exception ex)
            {
                string preview = Convert.ToHexStringLower(mutated.AsSpan(0, Math.Min(mutated.Length, 128)));
                Assert.Fail(
                    $"YAML fuzz failure on seed=0x{DefaultSeed:X16}, iteration={iteration}, len={mutated.Length}, hex='{preview}': {ex}");
            }
        }
    }

    private static byte[] GenerateMutatedInput(DeterministicRandom rng)
    {
        string baseDoc = _seedCorpus[rng.NextInt32(0, _seedCorpus.Length)];
        List<byte> buffer = [.. Encoding.UTF8.GetBytes(baseDoc)];

        // Optionally prepend a UTF-8 BOM.
        if (rng.NextBoolean(0.08))
        {
            buffer.InsertRange(0, [0xEF, 0xBB, 0xBF]);
        }

        int mutations = rng.NextInt32(1, 16);
        for (int m = 0; m < mutations; m++)
        {
            int op = rng.NextInt32(0, 5);
            switch (op)
            {
                case 0: // Insert interesting token byte
                    if (buffer.Count < 4200)
                    {
                        int pos = rng.NextInt32(0, buffer.Count + 1);
                        buffer.Insert(pos, _alphabet[rng.NextInt32(0, _alphabet.Length)]);
                    }

                    break;

                case 1: // Replace with arbitrary byte (exercises invalid UTF-8)
                    if (buffer.Count > 0)
                    {
                        int pos = rng.NextInt32(0, buffer.Count);
                        buffer[pos] = (byte)rng.NextInt32(0, 256);
                    }

                    break;

                case 2: // Delete slice
                    if (buffer.Count > 0)
                    {
                        int pos = rng.NextInt32(0, buffer.Count);
                        int len = Math.Min(buffer.Count - pos, rng.NextInt32(1, 8));
                        buffer.RemoveRange(pos, len);
                    }

                    break;

                case 3: // Duplicate slice (exercises depth/node/scalar limits)
                    if (buffer.Count > 0 && buffer.Count < 2048)
                    {
                        int pos = rng.NextInt32(0, buffer.Count);
                        int len = Math.Min(buffer.Count - pos, rng.NextInt32(1, 32));
                        byte[] slice = buffer.GetRange(pos, len).ToArray();
                        buffer.InsertRange(pos, slice);
                    }

                    break;

                case 4: // Inject deep nesting burst
                    if (buffer.Count < 3000)
                    {
                        int depth = rng.NextInt32(2, 20);
                        for (int d = 0; d < depth; d++)
                        {
                            buffer.Add((byte)'[');
                        }

                        buffer.Add((byte)'1');
                        for (int d = 0; d < depth; d++)
                        {
                            buffer.Add((byte)']');
                        }
                    }

                    break;
            }
        }

        return [.. buffer];
    }
}
