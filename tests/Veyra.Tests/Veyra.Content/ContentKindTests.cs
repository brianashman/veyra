using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Content.Model;
using Veyra.Content.Yaml;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Time;
using Veyra.Core.Text;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
public sealed class ContentKindTests
{
    private static ContentModelParts Parts => BuiltInContent.Catalog.Model.Parts;

    [Fact]
    public void Time_Zone_Catalog_Compiles_To_Rules_That_Convert_Local_Times()
    {
        Parts.TimeZones.Should().ContainKey("America/Chicago");
        TimeZoneEntry chicago = Parts.TimeZones["America/Chicago"];
        var rules = TimeZoneRules.FromPosix(new TimeZoneId(chicago.Id), chicago.Posix);
        rules.GetUtcOffset(SimInstant.FromUtc(2026, 1, 15, 12)).Should().Be(TimeSpan.FromHours(-6));
        rules.GetUtcOffset(SimInstant.FromUtc(2026, 7, 15, 12)).Should().Be(TimeSpan.FromHours(-5));
    }

    [Theory]
    [InlineData("2026-01-01", true)]
    [InlineData("2026-01-19", true)]
    [InlineData("2026-05-25", true)]
    [InlineData("2026-07-03", true)]
    [InlineData("2026-07-04", false)]
    [InlineData("2026-11-26", true)]
    [InlineData("2026-12-25", true)]
    [InlineData("2027-12-31", true)]
    [InlineData("2026-03-02", false)]
    public void Us_Federal_Holidays_Follow_The_Documented_Rules(string date, bool holiday)
    {
        HolidayCalendar calendar = Parts.Holidays["veyra.core/us-federal"];
        calendar.IsHoliday(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(holiday);
    }

    // CP-AT-07 (Phase 1 catalog): no pick uses a build released after the install date, for any seed and any install date.
    [Fact]
    public void Os_Build_Picks_Are_Never_Released_After_The_Install_Date()
    {
        foreach (OsBuildCatalog catalog in Parts.OsCatalogs.Values)
        {
            DateOnly earliest = catalog.Entries.Min(e => e.ReleasedOn);
            for (ulong seed = 1; seed <= 200; seed++)
            {
                var random = DeterministicRandom.Open(RandomStreamKey.Root(seed) / "os");
                DateOnly install = earliest.AddDays(random.NextInt32(0, 3000));
                OsBuildEntry pick = catalog.Pick(install, 0.6, random);
                pick.ReleasedOn.Should().BeOnOrBefore(install, catalog.Id);
            }
        }
    }

    [Fact]
    public void Os_Build_Pick_Fails_Cleanly_Before_Any_Release()
    {
        OsBuildCatalog catalog = Parts.OsCatalogs["veyra.core/os-builds/windows-server"];
        var random = DeterministicRandom.Open(RandomStreamKey.Root(1));
        Action act = () => catalog.Pick(new DateOnly(2010, 1, 1), 0.5, random);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Attack_Catalog_Knows_The_Phase1_Techniques_And_Their_Tactics()
    {
        AttackCatalog attack = Parts.AttackCatalogs.Values.Single();
        attack.Find("T1110.003")!.Name.Should().Be("Password Spraying");
        attack.Find("T1110.003")!.Tactics.Should().Equal("credential-access");
        attack.Find("T9999").Should().BeNull();
        attack.Techniques.Should().OnlyContain(t => !t.Revoked && !t.Deprecated);
    }

    [Fact]
    public void Grammar_Expansion_Is_Deterministic_And_Bounded()
    {
        Grammar grammar = Parts.Grammars["veyra.core/windows-default-hostname"];
        string a = grammar.Expand(DeterministicRandom.Open(RandomStreamKey.Root(5)));
        string b = grammar.Expand(DeterministicRandom.Open(RandomStreamKey.Root(5)));
        a.Should().Be(b).And.MatchRegex("^WIN-[0-9A-F]{8}$");
        HashSet<string> distinct = [];
        for (ulong seed = 0; seed < 50; seed++)
        {
            distinct.Add(grammar.Expand(DeterministicRandom.Open(RandomStreamKey.Root(seed))));
        }

        distinct.Count.Should().BeGreaterThan(45);
    }

    [Fact]
    public void Mustache_Renders_Variables_Sections_And_Inverted_Sections()
    {
        var context = new Dictionary<string, object?>
        {
            ["name"] = "Ada",
            ["items"] = new List<object?> { new Dictionary<string, object?> { ["id"] = "a" }, new Dictionary<string, object?> { ["id"] = "b" } },
            ["flag"] = true,
            ["none"] = new List<object?>(),
            ["nested"] = new Dictionary<string, object?> { ["deep"] = new Dictionary<string, object?> { ["v"] = 7 } },
        };
        Mustache.Render("Hi {{ name }}! {{#items}}[{{id}}]{{/items}}{{#flag}}Y{{/flag}}{{^none}}empty{{/none}}{{^flag}}N{{/flag}} {{nested.deep.v}} {{! note }}{{missing}}.", context).Should().Be("Hi Ada! [a][b]Yempty 7 .");
    }

    [Theory]
    [InlineData("{{#a}}x")]
    [InlineData("x{{/a}}")]
    [InlineData("{{> partial}}")]
    [InlineData("{{unterminated")]
    public void Mustache_Rejects_Malformed_Or_Unsupported_Templates(string template)
    {
        Mustache.Paths(template, out string? error);
        error.Should().NotBeNull();
    }

    [Fact]
    public void Every_Pack_Document_Round_Trips_Yaml_To_Tree_To_Json_To_Tree()
    {
        int documents = 0;
        foreach (global::Veyra.Content.ContentFileInfo file in new global::Veyra.Content.Catalog.EmbeddedContentSource().ListFiles().Where(f => f.RelativePath.EndsWith(".yaml", StringComparison.Ordinal)))
        {
            using System.IO.Stream stream = new global::Veyra.Content.Catalog.EmbeddedContentSource().OpenRead(file.RelativePath);
            using var memory = new System.IO.MemoryStream();
            stream.CopyTo(memory);
            YamlParseResult parsed = RestrictedYamlParser.Parse(memory.ToArray(), file.RelativePath);
            parsed.Root.Should().NotBeNull(file.RelativePath);
            var tree = ContentNode.FromYaml(parsed.Root!);
            var again = ContentNode.FromJson(tree.ToJson());
            again.Equals(tree).Should().BeTrue(file.RelativePath);
            documents++;
        }

        documents.Should().BeGreaterThan(15);
    }


    // The exported schemas and the compilers agree: every document of the built-in pack has all required spec keys and no spec key outside its schema.
    [Fact]
    public void Every_Pack_Document_Conforms_To_The_Exported_Kind_Schema()
    {
        var source = new global::Veyra.Content.Catalog.EmbeddedContentSource();
        HashSet<string> kinds = [];
        foreach (global::Veyra.Content.ContentFileInfo file in source.ListFiles().Where(f => f.RelativePath.EndsWith(".yaml", StringComparison.Ordinal)))
        {
            using System.IO.Stream stream = source.OpenRead(file.RelativePath);
            using var memory = new System.IO.MemoryStream();
            stream.CopyTo(memory);
            var tree = ContentNode.FromYaml(RestrictedYamlParser.Parse(memory.ToArray(), file.RelativePath).Root!);
            string kind = tree.Get("kind")!.StringValue;
            kinds.Add(kind);
            if (kind == "ContentPack")
            {
                continue;
            }

            (System.Collections.Immutable.ImmutableArray<string> required, System.Collections.Immutable.ImmutableArray<string> optional) = global::Veyra.Content.Schema.KindSchemas.SpecKeys(kind)!.Value;
            ContentNode spec = tree.Get("spec")!;
            foreach (string key in required)
            {
                spec.Get(key).Should().NotBeNull(file.RelativePath + ": missing " + key);
            }

            foreach (string key in spec.Members.Select(m => m.Key))
            {
                required.Concat(optional).Should().Contain(key, file.RelativePath);
            }
        }

        kinds.Should().BeEquivalentTo(global::Veyra.Content.Schema.KindSchemas.Kinds);
        foreach (string kind in global::Veyra.Content.Schema.KindSchemas.Kinds)
        {
            using var json = System.Text.Json.JsonDocument.Parse(global::Veyra.Content.Schema.KindSchemas.Export(kind));
            json.RootElement.GetProperty("properties").GetProperty("kind").GetProperty("const").GetString().Should().Be(kind);
        }
    }

    // Every diagnostic code the product defines can be explained.
    [Fact]
    public void Every_Defined_Diagnostic_Code_Has_An_Explanation()
    {
        IEnumerable<string> codes = new[] { typeof(global::Veyra.Content.ContentDiagnosticCodes), typeof(global::Veyra.Content.Safety.SafetyCodes) }
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);
        foreach (string code in codes.Distinct())
        {
            global::Veyra.Content.Safety.DiagnosticExplanations.Explain(code).Should().NotBeNullOrWhiteSpace(code);
        }
    }

    [Fact]
    public void Distributions_Match_Their_Parameters_And_Are_Deterministic()
    {
        var random = DeterministicRandom.Open(RandomStreamKey.Root(11));
        double Mean(Distribution d, int n) => Enumerable.Range(0, n).Average(_ => d.Sample(random));
        Mean(Distribution.Uniform(10, 20), 5000).Should().BeApproximately(15, 0.3);
        Mean(Distribution.Normal(100, 5), 5000).Should().BeApproximately(100, 0.5);
        Mean(Distribution.Exponential(30), 8000).Should().BeApproximately(30, 1.5);
        Mean(Distribution.Poisson(4), 8000).Should().BeApproximately(4, 0.2);
        Mean(Distribution.LogNormal(60, 0.3), 5000).Should().BeApproximately(60 * Math.Exp(0.045), 2.0);
        Enumerable.Range(0, 2000).Select(_ => Distribution.TruncatedNormal(50, 20, 40, 60).Sample(random)).Should().OnlyContain(x => x >= 40 && x <= 60);
        Distribution.Normal(0, 1).Sample(DeterministicRandom.Open(RandomStreamKey.Root(3))).Should().Be(Distribution.Normal(0, 1).Sample(DeterministicRandom.Open(RandomStreamKey.Root(3))));
    }

    [Theory]
    [InlineData("PT15M", 900)]
    [InlineData("P2D", 172800)]
    [InlineData("PT8H20M", 30000)]
    [InlineData("PT0.5S", 0.5)]
    [InlineData("08:40", 31200)]
    [InlineData("12.5", 12.5)]
    public void Quantities_Parse(string text, double expected)
    {
        ValueParsers.TryParseQuantity(text, out double value).Should().BeTrue();
        value.Should().BeApproximately(expected, 1e-9);
    }

    [Theory]
    [InlineData("P")]
    [InlineData("PT")]
    [InlineData("15 minutes")]
    [InlineData("25:00")]
    public void Malformed_Quantities_Are_Rejected(string text) => ValueParsers.TryParseQuantity(text, out _).Should().BeFalse();

}
