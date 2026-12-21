using System;
using System.Text;
using AwesomeAssertions;
using Veyra.Content;
using Veyra.Content.Yaml;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class RestrictedYamlParserTests
{
    [Fact]
    public void Parse_ValidDocument_PreservesScalarsAsTextWithoutImplicitTyping()
    {
        string yaml = """
            apiVersion: veyra/v1
            country: NO
            enabled: yes
            octal: 012
            number: 42
            quoted: "true"
            items:
              - on
              - null
            """.Replace("\r\n", "\n", System.StringComparison.Ordinal);

        YamlParseResult result = RestrictedYamlParser.Parse(
            Encoding.UTF8.GetBytes(yaml),
            file: "pack.yaml",
            packId: "veyra.core");

        result.IsSuccess.Should().BeTrue(
            because: string.Join("; ", result.Diagnostics));
        result.Diagnostics.Should().BeEmpty();
        result.Root.Should().BeOfType<YamlMapping>();

        var root = (YamlMapping)result.Root!;
        GetScalar(root, "apiVersion").Value.Should().Be("veyra/v1");
        GetScalar(root, "country").Value.Should().Be("NO");
        GetScalar(root, "enabled").Value.Should().Be("yes");
        GetScalar(root, "octal").Value.Should().Be("012");
        GetScalar(root, "number").Value.Should().Be("42");
        GetScalar(root, "quoted").IsQuoted.Should().BeTrue();
        GetScalar(root, "quoted").Value.Should().Be("true");

        root.TryGetValue("items", out YamlValue? itemsNode).Should().BeTrue();
        var items = (YamlSequence)itemsNode!;
        items.Items.Should().HaveCount(2);
        ((YamlScalar)items.Items[0]).Value.Should().Be("on");
        ((YamlScalar)items.Items[1]).Value.Should().Be("null");
    }

    [Fact]
    public void Parse_Anchor_IsRejectedWithExactLocation()
    {
        string yaml = "base: &anchor value\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "anchor.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.YamlAnchorForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 1 &&
            d.Location.Value.Column == 7);
    }

    [Fact]
    public void Parse_Alias_IsRejectedWithExactLocation()
    {
        string yaml = "a: &x 1\nb: *x\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "alias.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlAnchorForbidden);
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.YamlAliasForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 2 &&
            d.Location.Value.Column == 4);
    }

    [Fact]
    public void Parse_AliasBomb_TerminatesImmediatelyWithoutExpansion()
    {
        string yaml = """
            a: &a ["lol", "lol", "lol", "lol", "lol", "lol", "lol", "lol", "lol"]
            b: &b [*a, *a, *a, *a, *a, *a, *a, *a, *a]
            c: &c [*b, *b, *b, *b, *b, *b, *b, *b, *b]
            d: &d [*c, *c, *c, *c, *c, *c, *c, *c, *c]
            e: &e [*d, *d, *d, *d, *d, *d, *d, *d, *d]
            f: &f [*e, *e, *e, *e, *e, *e, *e, *e, *e]
            g: &g [*f, *f, *f, *f, *f, *f, *f, *f, *f]
            h: &h [*g, *g, *g, *g, *g, *g, *g, *g, *g]
            i: &i [*h, *h, *h, *h, *h, *h, *h, *h, *h]
            """.Replace("\r\n", "\n", System.StringComparison.Ordinal);

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "bomb.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlAnchorForbidden);
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlAliasForbidden);
        result.NodeCount.Should().BeLessThan(200);
    }

    [Fact]
    public void Parse_MergeKey_IsRejectedWithExactLocation()
    {
        string yaml = "base:\n  a: 1\nderived:\n  <<: value\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "merge.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.YamlMergeKeyForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 4 &&
            d.Location.Value.Column == 3);
    }

    [Fact]
    public void Parse_ExplicitTag_IsRejectedWithExactLocation()
    {
        string yaml = "value: !!str hello\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "tag.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.YamlExplicitTagForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 1 &&
            d.Location.Value.Column == 8);
    }

    [Fact]
    public void Parse_CustomTagDirective_IsRejectedWithVy1026()
    {
        string yaml = "%TAG !e! tag:example.com,2000:app/\n---\nname: test\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "tag-directive.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlExplicitTagForbidden);
    }

    [Fact]
    public void Parse_MultipleDocuments_IsRejected()
    {
        string yaml = "a: 1\n---\nb: 2\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "multi.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.YamlMultipleDocuments &&
            d.Location.HasValue &&
            d.Location.Value.Line == 2);
    }

    [Fact]
    public void Parse_DuplicateMappingKey_IsRejectedWithExactLocation()
    {
        string yaml = "name: first\nother: ok\nname: second\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "dup.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.YamlDuplicateKey &&
            d.Location.HasValue &&
            d.Location.Value.Line == 3 &&
            d.Location.Value.Column == 1);
    }

    [Fact]
    public void Parse_CrLineEnding_IsRejectedWithVy1405()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("a: 1\r\nb: 2\r\n");

        YamlParseResult result = RestrictedYamlParser.Parse(bytes, file: "crlf.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.LineEndingCrForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 1 &&
            d.Location.Value.Column == 5);
    }

    [Fact]
    public void Parse_Utf8Bom_IsRejectedWithVy1002()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("a: 1\n")];

        YamlParseResult result = RestrictedYamlParser.Parse(bytes, file: "bom.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d =>
            d.Code == ContentDiagnosticCodes.EncodingBomForbidden &&
            d.Location.HasValue &&
            d.Location.Value.Line == 1 &&
            d.Location.Value.Column == 1);
    }

    [Fact]
    public void Parse_ExcessiveDepth_IsRejectedWithoutStackOverflow()
    {
        string yaml = new string('[', 70) + "1" + new string(']', 70) + "\n";

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "deep.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlDepthLimitExceeded);
        result.MaxDepthObserved.Should().Be(ContentLimits.DefaultMaxYamlDepth + 1);
    }

    [Fact]
    public void Parse_ExcessiveNodes_IsRejected()
    {
        StringBuilder sb = new();
        sb.Append("items: [");
        for (int i = 0; i < 40; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(i);
        }

        sb.Append("]\n");

        ContentLimits limits = ContentLimits.Default with { MaxYamlNodes = 15 };
        YamlParseResult result = RestrictedYamlParser.ParseText(sb.ToString(), file: "nodes.yaml", limits: limits);

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlNodeLimitExceeded);
    }

    [Fact]
    public void Parse_OversizeFile_IsRejected()
    {
        string yaml = "text: \"" + new string('a', 512) + "\"\n";
        ContentLimits limits = ContentLimits.Default with { MaxYamlFileBytes = 128 };

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "oversize.yaml", limits: limits);

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.FileSizeLimitExceeded);
    }

    [Fact]
    public void Parse_OversizeScalar_IsRejected()
    {
        string yaml = "text: \"" + new string('b', 128) + "\"\n";
        ContentLimits limits = ContentLimits.Default with { MaxScalarLengthBytes = 64 };

        YamlParseResult result = RestrictedYamlParser.ParseText(yaml, file: "scalar.yaml", limits: limits);

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlScalarLengthExceeded);
    }

    [Fact]
    public void Parse_EmptyFile_IsRejectedWithVy1022()
    {
        YamlParseResult result = RestrictedYamlParser.ParseText("", file: "empty.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlEmptyDocument);
    }

    [Fact]
    public void Parse_FuzzCrashInput_ReturnsSyntaxErrorWithoutThrowing()
    {
        // Regression test for YamlDotNet 18.1.2 Scanner.ScanPlainScalar throwing
        // InvalidOperationException (found by YamlFrontEndFuzzTests seed 0x564559524159414D iter 0).
        byte[] bytes = Convert.FromHexString(
            "6475703a20310a6475703a20320a5b5b3a20310a64750a6475703a20320a5b5b5b6475703a20310a6475703a20322c0a5b5b5b5b5b5b3c5b5b5b5b34735d5d5d5d5d235d5d5d5d5b5b5b5b5b5b5b315d5d5d");

        YamlParseResult result = RestrictedYamlParser.Parse(bytes, file: "fuzz-regression.yaml");

        result.IsSuccess.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.YamlSyntaxError);
    }

    private static YamlScalar GetScalar(YamlMapping mapping, string key)
    {
        mapping.TryGetValue(key, out YamlValue? value).Should().BeTrue();
        return value.Should().BeOfType<YamlScalar>().Subject;
    }
}
