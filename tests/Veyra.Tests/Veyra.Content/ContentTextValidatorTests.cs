using System.Collections.Generic;
using System.IO;
using System.Text;
using AwesomeAssertions;
using Veyra.Content;
using Veyra.Content.Reading;
using Veyra.Core.Validation;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class ContentTextValidatorTests
{
    [Fact]
    public void TryDecodeStrictUtf8Lf_ValidText_Succeeds()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("alpha: 1\nbeta: \"café\"\n");
        List<Diagnostic> diagnostics = [];

        bool ok = ContentTextValidator.TryDecodeStrictUtf8Lf(
            bytes,
            new DiagnosticLocation(Pack: "test", File: "a.yaml"),
            diagnostics,
            out string? text);

        ok.Should().BeTrue();
        diagnostics.Should().BeEmpty();
        text.Should().Be("alpha: 1\nbeta: \"café\"\n");
    }

    [Fact]
    public void TryDecodeStrictUtf8Lf_RejectsUtf8Bom()
    {
        byte[] content = Encoding.UTF8.GetBytes("key: value\n");
        byte[] withBom = [0xEF, 0xBB, 0xBF, .. content];
        List<Diagnostic> diagnostics = [];

        bool ok = ContentTextValidator.TryDecodeStrictUtf8Lf(
            withBom,
            new DiagnosticLocation(File: "bom.yaml"),
            diagnostics,
            out string? text);

        ok.Should().BeFalse();
        text.Should().Be("key: value\n");
        diagnostics.Should().ContainSingle(d =>
            d.Code == ContentDiagnosticCodes.EncodingBomForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 1 &&
            d.Location.Value.Column == 1);
    }

    [Fact]
    public void TryDecodeStrictUtf8Lf_RejectsCrBytesWithVy1405AndExactPosition()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("line1\nline2\r\nline3\n");
        List<Diagnostic> diagnostics = [];

        bool ok = ContentTextValidator.TryDecodeStrictUtf8Lf(
            bytes,
            new DiagnosticLocation(File: "crlf.yaml"),
            diagnostics,
            out string? _);

        ok.Should().BeFalse();
        diagnostics.Should().ContainSingle(d =>
            d.Code == ContentDiagnosticCodes.LineEndingCrForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 2 &&
            d.Location.Value.Column == 6);
    }

    [Fact]
    public void TryDecodeStrictUtf8Lf_RejectsInvalidUtf8()
    {
        byte[] bytes = [0x61, 0x0A, 0x62, 0xFF, 0xFE, 0x0A];
        List<Diagnostic> diagnostics = [];

        bool ok = ContentTextValidator.TryDecodeStrictUtf8Lf(
            bytes,
            new DiagnosticLocation(File: "bad.yaml"),
            diagnostics,
            out string? text);

        ok.Should().BeFalse();
        text.Should().BeNull();
        diagnostics.Should().ContainSingle(d =>
            d.Code == ContentDiagnosticCodes.EncodingInvalidUtf8 &&
            d.Location.HasValue &&
            d.Location.Value.Line == 2 &&
            d.Location.Value.Column == 2);
    }

    [Fact]
    public void TryReadBoundedBytes_RejectsOversizedStream()
    {
        using MemoryStream stream = new(new byte[128]);
        List<Diagnostic> diagnostics = [];

        bool ok = ContentTextValidator.TryReadBoundedBytes(
            stream,
            maxBytes: 64,
            new DiagnosticLocation(File: "big.yaml"),
            out byte[] bytes,
            diagnostics);

        ok.Should().BeFalse();
        bytes.Should().BeEmpty();
        diagnostics.Should().ContainSingle(d => d.Code == ContentDiagnosticCodes.FileSizeLimitExceeded);
    }
}
