using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using Veyra.Content.Locking;
using Veyra.Content.Reading;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class PackDigestAndLockTests
{
    [Fact]
    public void ComputeDigest_FolderAndZipArchive_ProduceIdenticalDigests()
    {
        (string Path, string Content)[] files =
        [
            ("pack.yaml", "apiVersion: veyra/v1\nkind: ContentPack\n"),
            ("blueprints/small-business.yaml", "apiVersion: veyra/v1\nkind: EnvironmentBlueprint\n"),
            ("LICENSES/notice.txt", "Synthetic test license.\n"),
        ];

        var folderLike = MemoryContentSource.FromUtf8("folder", files);

        using MemoryStream zipStream = new();
        using (ZipArchive archive = new(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            // Intentionally write in reverse order and with NoCompression vs Optimal to verify invariance.
            for (int i = files.Length - 1; i >= 0; i--)
            {
                CompressionLevel level = i % 2 == 0 ? CompressionLevel.Optimal : CompressionLevel.NoCompression;
                ZipArchiveEntry entry = archive.CreateEntry(files[i].Path, level);
                entry.LastWriteTime = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
                using Stream stream = entry.Open();
                byte[] bytes = Encoding.UTF8.GetBytes(files[i].Content);
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        zipStream.Position = 0;
        ZipContentSourceOpenResult openResult = ZipContentSource.Open(zipStream, "pack.veyrapack");
        openResult.IsSuccess.Should().BeTrue();
        using ZipContentSource zipSource = openResult.Source!;

        string folderDigest = PackDigestCalculator.ComputeDigest(folderLike);
        string zipDigest = PackDigestCalculator.ComputeDigest(zipSource);

        zipDigest.Should().Be(folderDigest);
        folderDigest.Should().StartWith("sha256:");
        folderDigest.Length.Should().Be("sha256:".Length + 64);
    }

    [Fact]
    public void ComputeDigest_MatchesManualSpecFormula()
    {
        byte[] aBytes = Encoding.UTF8.GetBytes("alpha\n");
        byte[] bBytes = Encoding.UTF8.GetBytes("beta\n");
        var source = MemoryContentSource.FromUtf8(
            "manual",
            ("b.yaml", "beta\n"),
            ("a.yaml", "alpha\n"));

        byte[] aHash = SHA256.HashData(aBytes);
        byte[] bHash = SHA256.HashData(bBytes);

        using MemoryStream concat = new();
        concat.Write(Encoding.UTF8.GetBytes("a.yaml"));
        concat.WriteByte(0x00);
        concat.Write(aHash);
        concat.Write(Encoding.UTF8.GetBytes("b.yaml"));
        concat.WriteByte(0x00);
        concat.Write(bHash);

        string expected = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(concat.ToArray()));
        PackDigestCalculator.ComputeDigest(source).Should().Be(expected);
    }

    [Fact]
    public void ContentLock_JsonRoundTrip_PreservesFieldsAndUsesLf()
    {
        ContentLock original = new(
            ContentLock.ExpectedFormat,
            ContentLock.ExpectedApiVersion,
            [
                new ContentLockPack(
                    "veyra.core",
                    "0.1.0",
                    "sha256:0d6f3b0c2a7e4b51c8f9d2e6a1b7c3f05e9d8a4b2c6e1f7a3d5b9c0e2f4a6b8d",
                    "builtin"),
            ],
            new ContentLockItems(
                "veyra.core/small-business",
                ["veyra.core/rdp-password-spray"],
                "veyra.core/baseline-recommended"));

        string json = original.ToJsonString();

        json.Should().NotContain("\r");
        json.Should().Contain("\"format\": \"veyra.content-lock/1\"");
        json.Should().Contain("\"apiVersion\": \"veyra/v1\"");
        json.Should().Contain("\"sensorPosture\": \"veyra.core/baseline-recommended\"");

        var roundTripped = ContentLock.FromJsonString(json);
        roundTripped.Format.Should().Be(original.Format);
        roundTripped.ApiVersion.Should().Be(original.ApiVersion);
        roundTripped.Packs.Should().Equal(original.Packs);
        roundTripped.Items.Blueprint.Should().Be(original.Items.Blueprint);
        roundTripped.Items.Scenarios.Should().Equal(original.Items.Scenarios);
        roundTripped.Items.SensorPosture.Should().Be(original.Items.SensorPosture);
    }

    [Fact]
    public void ContentLock_StreamRoundTrip_MatchesBytesRoundTrip()
    {
        ContentLock original = new(
            ContentLock.ExpectedFormat,
            ContentLock.ExpectedApiVersion,
            [],
            new ContentLockItems("veyra.core/small-business", [], "veyra.core/windows-default"));

        using MemoryStream stream = new();
        original.WriteTo(stream);
        byte[] streamBytes = stream.ToArray();
        streamBytes.Should().Equal(original.ToUtf8JsonBytes());

        stream.Position = 0;
        var fromStream = ContentLock.ReadFrom(stream);
        fromStream.Items.Blueprint.Should().Be("veyra.core/small-business");
        fromStream.Items.Scenarios.Should().BeEmpty();
    }
}
