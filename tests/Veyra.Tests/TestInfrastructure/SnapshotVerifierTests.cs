using System;
using System.Globalization;
using System.IO;
using System.Text;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.TestInfrastructure;

[Trait(TestTraits.Category, TestTraits.Categories.Snapshot)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class SnapshotVerifierTests : IDisposable
{
    private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly string _tempDir;

    public SnapshotVerifierTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"veyra-snap-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Verify_WhenBaselineMatches_SucceedsAndDeletesStaleReceivedFile()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, nameof(Verify_WhenBaselineMatches_SucceedsAndDeletesStaleReceivedFile), "txt");
        File.WriteAllText(verifiedPath, "alpha\nbeta\n", _utf8NoBom);
        File.WriteAllText(receivedPath, "stale\n", _utf8NoBom);

        SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            nameof(Verify_WhenBaselineMatches_SucceedsAndDeletesStaleReceivedFile),
            "alpha\nbeta\n",
            "txt",
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false));

        File.Exists(receivedPath).Should().BeFalse();
    }

    [Fact]
    public void Verify_WhenBaselineIsMissing_WritesReceivedFileAndThrows()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "MissingBaseline", "json");

        Action act = () => SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "MissingBaseline",
            "{\"ok\":true}\n",
            "json",
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false));

        act.Should().Throw<SnapshotMismatchException>()
            .Which.Message.Should().Contain("baseline is missing")
            .And.Contain("+{\"ok\":true}");
        File.Exists(verifiedPath).Should().BeFalse();
        File.ReadAllText(receivedPath, _utf8NoBom).Should().Be("{\"ok\":true}\n");
    }

    [Fact]
    public void Verify_WhenMismatch_WritesReceivedAndReportsUnifiedDiff()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "Mismatch", "txt");
        File.WriteAllText(verifiedPath, "line1\nline2\nline3\nline4\n", _utf8NoBom);

        Action act = () => SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "Mismatch",
            "line1\nline2-changed\nline3\nline4\n",
            "txt",
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false));

        SnapshotMismatchException ex = act.Should().Throw<SnapshotMismatchException>().Which;
        ex.Message.Should().Contain("--- Mismatch.verified.txt");
        ex.Message.Should().Contain("+++ Mismatch.received.txt");
        ex.Message.Should().Contain("-line2");
        ex.Message.Should().Contain("+line2-changed");
        File.ReadAllText(receivedPath, _utf8NoBom).Should().Be("line1\nline2-changed\nline3\nline4\n");
    }

    [Fact]
    public void Verify_WhenAcceptEnabledOutsideCi_WritesBaselineAndDeletesStaleReceived()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "AcceptNew", "txt");
        File.WriteAllText(receivedPath, "old\n", _utf8NoBom);

        SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "AcceptNew",
            "accepted\ncontent\n",
            "txt",
            options: new SnapshotOptions(AcceptSnapshots: true, IsCi: false));

        File.ReadAllBytes(verifiedPath).Should().Equal(_utf8NoBom.GetBytes("accepted\ncontent\n"));
        File.Exists(receivedPath).Should().BeFalse();
    }

    [Fact]
    public void Verify_WhenAcceptEnabledInCi_RefusesToUpdateBaseline()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "CiBlocksAccept", "txt");
        File.WriteAllText(verifiedPath, "baseline\n", _utf8NoBom);

        Action act = () => SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "CiBlocksAccept",
            "updated\n",
            "txt",
            options: new SnapshotOptions(AcceptSnapshots: true, IsCi: true));

        act.Should().Throw<SnapshotMismatchException>()
            .Which.Message.Should().Contain("disabled in CI");
        File.ReadAllText(verifiedPath, _utf8NoBom).Should().Be("baseline\n");
        File.ReadAllText(receivedPath, _utf8NoBom).Should().Be("updated\n");
    }

    [Fact]
    public void Verify_WhenCrlfMismatchOnLfSnapshot_FailsWithVisibleCrMarker()
    {
        (string verifiedPath, _) = SnapshotVerifier.GetPaths(_tempDir, "LineEndingMismatch", "txt");
        File.WriteAllBytes(verifiedPath, _utf8NoBom.GetBytes("hello\nworld\n"));

        Action act = () => SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "LineEndingMismatch",
            "hello\r\nworld\r\n",
            "txt",
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false));

        act.Should().Throw<SnapshotMismatchException>()
            .Which.Message.Should().Contain("<CR>");
    }

    [Fact]
    public void Verify_WhenExactCrlf_PreservesCrlfBytesAndUsesCrlfSuffix()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "Email", "eml", exactCrlf: true);
        verifiedPath.Should().EndWith("Email.verified.crlf.eml");
        receivedPath.Should().EndWith("Email.received.crlf.eml");

        string email = "Subject: Test\r\n\r\nHello\r\n";
        SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "Email",
            email,
            "eml",
            exactCrlf: true,
            options: new SnapshotOptions(AcceptSnapshots: true, IsCi: false));

        File.ReadAllBytes(verifiedPath).Should().Equal(_utf8NoBom.GetBytes(email));

        SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "Email",
            email,
            "eml",
            exactCrlf: true,
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false));
    }

    [Fact]
    public void Verify_WhenAcceptingCrInNonCrlfSnapshot_ThrowsInvalidOperationException()
    {
        Action act = () => SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "RejectCrAccept",
            "a\r\nb\r\n",
            "txt",
            exactCrlf: false,
            options: new SnapshotOptions(AcceptSnapshots: true, IsCi: false));

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("exactCrlf: true");
    }

    [Fact]
    public void Verify_WithVariant_IncludesVariantInSnapshotPaths()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "Render", "txt", variant: "dark", exactCrlf: false);

        verifiedPath.Should().EndWith("Render.dark.verified.txt");
        receivedPath.Should().EndWith("Render.dark.received.txt");
    }

    [Fact]
    public void Verify_WhenDiffIsHuge_TruncatesOutput()
    {
        StringBuilder expected = new();
        StringBuilder actual = new();
        for (int i = 0; i < 200; i++)
        {
            expected.Append(CultureInfo.InvariantCulture, $"old-line-{i}\n");
            actual.Append(CultureInfo.InvariantCulture, $"new-line-{i}\n");
        }

        (string verifiedPath, _) = SnapshotVerifier.GetPaths(_tempDir, "HugeDiff", "txt");
        File.WriteAllText(verifiedPath, expected.ToString(), _utf8NoBom);

        Action act = () => SnapshotVerifier.VerifyAtDirectory(
            _tempDir,
            "HugeDiff",
            actual.ToString(),
            "txt",
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false, MaxDiffLines: 15, MaxDiffChars: 1024));

        SnapshotMismatchException ex = act.Should().Throw<SnapshotMismatchException>().Which;
        ex.Diff.Should().NotBeNull();
        ex.Diff!.Should().Contain("diff truncated");
    }

    [Fact]
    public void VerifyBytes_WhenBinaryDiffers_ReportsOffsetAndHex()
    {
        (string verifiedPath, string receivedPath) = SnapshotVerifier.GetPaths(_tempDir, "Binary", "bin");
        File.WriteAllBytes(verifiedPath, [0x00, 0x01, 0x02, 0xFF]);

        Action act = () => SnapshotVerifier.VerifyBytesAtDirectory(
            _tempDir,
            "Binary",
            [0x00, 0x01, 0xAA, 0xFF],
            "bin",
            options: new SnapshotOptions(AcceptSnapshots: false, IsCi: false));

        act.Should().Throw<SnapshotMismatchException>()
            .Which.Message.Should().Contain("offset 0x2")
            .And.Contain("02")
            .And.Contain("AA");
        File.ReadAllBytes(receivedPath).Should().Equal([0x00, 0x01, 0xAA, 0xFF]);
    }
}
