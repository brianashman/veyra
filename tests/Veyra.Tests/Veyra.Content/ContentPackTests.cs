using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Content;
using Veyra.Content.Catalog;
using Veyra.Content.Locking;
using Veyra.Content.Reading;
using Veyra.Core.Validation;
using Veyra.Infrastructure;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
public sealed class ContentPackTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "veyra-pack-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    // CP-AT-01 (Phase 1 scope): the built-in pack validates with zero diagnostics and compiles.
    [Fact]
    public void BuiltIn_Pack_Validates_With_Zero_Diagnostics_And_Compiles()
    {
        ContentLoadResult result = BuiltInContent.Validate();
        result.Diagnostics.Should().BeEmpty(string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
        result.Catalog.Should().NotBeNull();
        result.Catalog!.PackId.Should().Be("veyra.core");
        result.Catalog.Scenarios.Select(s => s.Name).Should().BeEquivalentTo("rdp-password-spray", "stale-mobile-lockouts", "admin-discovery-troubleshooting");
        result.Catalog.Scenarios.Should().OnlyContain(s => s.Questions.Length >= 4);
        BuiltInContent.Model.Parts.Datasets.Weighted["given-names.en-US"].Values.Length.Should().BeGreaterThan(50);
    }

    // CP-AT-01: the digest depends only on the file bytes (LF is enforced by .gitattributes), so it is identical on every OS.
    [Fact]
    public void BuiltIn_Pack_Digest_Is_Stable_And_Matches_The_Source_Folder()
    {
        string repository = FindRepositoryRoot();
        string folder = Path.Combine(repository, "content", "packs", "veyra.core");
        string fromFolder = PackDigestCalculator.ComputeDigest(new FolderContentSource(folder));
        BuiltInContent.Catalog.Digest.Should().Be(fromFolder);
        BuiltInContent.Catalog.Digest.Should().StartWith("sha256:").And.HaveLength(7 + 64);
    }

    // CP-AT-02: folder and .veyrapack forms of the same pack have identical digests.
    [Fact]
    public void Folder_And_Archive_Forms_Have_Identical_Digests()
    {
        string folder = Path.Combine(FindRepositoryRoot(), "content", "packs", "veyra.core");
        string archive = Path.Combine(_temp, "veyra.core.veyrapack");
        Directory.CreateDirectory(_temp);
        using (FileStream output = File.Create(archive))
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
        {
            foreach (ContentFileInfo file in new FolderContentSource(folder).ListFiles().Reverse())
            {
                ZipArchiveEntry entry = zip.CreateEntry(file.RelativePath, file.RelativePath.Length % 2 == 0 ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                entry.LastWriteTime = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
                using Stream target = entry.Open();
                using FileStream source = File.OpenRead(Path.Combine(folder, file.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                source.CopyTo(target);
            }
        }

        using FileStream stream = File.OpenRead(archive);
        ZipContentSourceOpenResult opened = ZipContentSource.Open(stream, "test", leaveOpen: true);
        opened.Source.Should().NotBeNull(string.Join("; ", opened.Diagnostics.Select(d => d.ToString())));
        using ZipContentSource source2 = opened.Source!;
        PackDigestCalculator.ComputeDigest(source2).Should().Be(BuiltInContent.Catalog.Digest);
        ContentLoader.Load(source2, "cli").Catalog.Should().NotBeNull();
    }

    // CP-AT-04/05 (Phase 1 diagnostics): every diagnostic code the loader adds has a triggering fixture with the expected location.
    [Theory]
    [InlineData("dataset-missing-provenance", ContentDiagnosticCodes.DatasetProvenanceMissing, "datasets/names.dataset.yaml")]
    [InlineData("dataset-bad-columns", ContentDiagnosticCodes.DatasetShapeInvalid, "datasets/names.tsv")]
    [InlineData("dataset-negative-weight", ContentDiagnosticCodes.DatasetWeightsInvalid, "datasets/names.tsv")]
    [InlineData("dataset-all-zero", ContentDiagnosticCodes.DatasetWeightsInvalid, "datasets/names.tsv")]
    [InlineData("placeholder-word", ContentDiagnosticCodes.PlaceholderVocabulary, "datasets/names.tsv")]
    [InlineData("placeholder-phrase", ContentDiagnosticCodes.PlaceholderVocabulary, "datasets/names.tsv")]
    [InlineData("missing-dataset-file", ContentDiagnosticCodes.ReferenceNotFound, "datasets/names.dataset.yaml")]
    [InlineData("bad-pack-id", ContentDiagnosticCodes.ManifestInvalid, "pack.yaml")]
    [InlineData("bad-version", ContentDiagnosticCodes.ManifestInvalid, "pack.yaml")]
    [InlineData("wrong-kind", ContentDiagnosticCodes.UnknownKind, "pack.yaml")]
    [InlineData("missing-field", ContentDiagnosticCodes.SchemaViolation, "pack.yaml")]
    [InlineData("crlf", ContentDiagnosticCodes.LineEndingCrForbidden, "datasets/names.tsv")]
    [InlineData("yaml-anchor", ContentDiagnosticCodes.YamlAnchorForbidden, "pack.yaml")]
    [InlineData("path-traversal", ContentDiagnosticCodes.PathTraversal, "")]
    [InlineData("unknown-misconfiguration", ContentDiagnosticCodes.ReferenceNotFound, "scenarios/one/scenario.yaml")]
    [InlineData("address-outside", ContentDiagnosticCodes.AddressNotSynthetic, "datasets/names.tsv")]
    [InlineData("internet-domain", ContentDiagnosticCodes.NameNotSynthetic, "datasets/names.tsv")]
    [InlineData("duplicate-timezone", ContentDiagnosticCodes.DuplicateId, "catalogs/zones.yaml")]
    [InlineData("template-unknown-path", ContentDiagnosticCodes.TemplateUnknownPath, "templates/set.yaml")]
    [InlineData("template-malformed", ContentDiagnosticCodes.TemplateInvalid, "templates/set.yaml")]
    [InlineData("grammar-missing-rule", ContentDiagnosticCodes.ReferenceNotFound, "templates/g.yaml")]
    [InlineData("bad-posix", ContentDiagnosticCodes.SchemaViolation, "catalogs/zones.yaml")]
    [InlineData("os-after-horizon", ContentDiagnosticCodes.SchemaViolation, "catalogs/os.yaml")]
    [InlineData("unknown-key", ContentDiagnosticCodes.SchemaViolation, "pack.yaml")]
    [InlineData("unknown-kind", ContentDiagnosticCodes.UnknownKind, "catalogs/x.yaml")]
    public void Invalid_Packs_Are_Rejected_With_The_Expected_Code_And_File(string fixture, string code, string file)
    {
        ContentLoadResult result = ContentLoader.Load(Fixture(fixture), "cli");
        result.Catalog.Should().BeNull();
        Diagnostic hit = result.Diagnostics.FirstOrDefault(d => d.Code == code)!;
        hit.Should().NotBeNull(fixture + ": " + string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
        if (file.Length > 0)
        {
            hit.Location!.Value.File.Should().Be(file);
        }
    }

    [Fact]
    public void Valid_Minimal_Pack_Compiles()
    {
        ContentLoadResult result = ContentLoader.Load(Fixture("valid"), "cli");
        result.Diagnostics.Should().BeEmpty(string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
        result.Catalog!.Datasets["sample.pack/names"].Values.Should().Equal("Maria", "James");
    }

    // CP-AT-08 (content part): the run's lock records the pack digest, and a changed pack is detected.
    [Fact]
    public void Content_Lock_Records_The_Pack_Digest()
    {
        ContentCatalog catalog = BuiltInContent.Catalog;
        var contentLock = new ContentLock(ContentLock.ExpectedFormat, ContentLock.ExpectedApiVersion, [new ContentLockPack(catalog.PackId, catalog.Version, catalog.Digest, catalog.Source)], new ContentLockItems("veyra.core/small-business", ["veyra.core/rdp-password-spray"], "builtin"));
        var round = ContentLock.FromUtf8JsonBytes(contentLock.ToUtf8JsonBytes());
        round.Packs.Single().Digest.Should().Be(catalog.Digest);
    }

    private static string FindRepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Veyra.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string Zones(string rows) => "apiVersion: veyra/v1\nkind: TimeZoneCatalog\nmetadata:\n  id: sample.pack/zones\nspec:\n  zones:\n" + rows;

    private static string Templates(string body) => "apiVersion: veyra/v1\nkind: TemplateSet\nmetadata:\n  id: sample.pack/set\nspec:\n  outputFormat: text\n  slots: [name]\n  templates:\n    - { id: t, file: templates/t.mustache, weight: 1 }\n";

    private static MemorySource Fixture(string name)
    {
        const string Manifest = "apiVersion: veyra/v1\nkind: ContentPack\nmetadata:\n  id: sample.pack\n  version: 1.0.0\n  title: t\nspec:\n  requires:\n    apiVersion: veyra/v1\n";
        const string Descriptor = "apiVersion: veyra/v1\nkind: Dataset\nmetadata:\n  id: sample.pack/names\nspec:\n  file: names.tsv\n  columns:\n    - name: value\n      type: string\n    - name: weight\n      type: double\n  weightColumn: weight\n  provenance:\n    source: authored\n    license: TBD-by-owner\n    retrieved: 2026-12-21\n    transformation: none\n";
        const string Tsv = "value\tweight\nMaria\t2\nJames\t1\n";
        MemorySource source = new();
        source.Add("pack.yaml", Manifest);
        source.Add("datasets/names.dataset.yaml", Descriptor);
        source.Add("datasets/names.tsv", Tsv);
        switch (name)
        {
            case "valid":
                break;
            case "dataset-missing-provenance":
                source.Add("datasets/names.dataset.yaml", Descriptor.Replace("    source: authored\n", string.Empty, StringComparison.Ordinal));
                break;
            case "dataset-bad-columns":
                source.Add("datasets/names.tsv", "value\tweight\nMaria\n");
                break;
            case "dataset-negative-weight":
                source.Add("datasets/names.tsv", "value\tweight\nMaria\t-1\nJames\t1\n");
                break;
            case "dataset-all-zero":
                source.Add("datasets/names.tsv", "value\tweight\nMaria\t0\nJames\t0\n");
                break;
            case "placeholder-word":
                source.Add("datasets/names.tsv", "value\tweight\nfoo\t1\n");
                break;
            case "placeholder-phrase":
                source.Add("datasets/names.tsv", "value\tweight\nJohn Doe\t1\n");
                break;
            case "missing-dataset-file":
                source.Remove("datasets/names.tsv");
                break;
            case "bad-pack-id":
                source.Add("pack.yaml", Manifest.Replace("sample.pack", "Bad_Id", StringComparison.Ordinal));
                break;
            case "bad-version":
                source.Add("pack.yaml", Manifest.Replace("1.0.0", "one", StringComparison.Ordinal));
                break;
            case "wrong-kind":
                source.Add("pack.yaml", Manifest.Replace("ContentPack", "Dataset", StringComparison.Ordinal));
                break;
            case "missing-field":
                source.Add("pack.yaml", Manifest.Replace("  title: t\n", string.Empty, StringComparison.Ordinal));
                break;
            case "crlf":
                source.Add("datasets/names.tsv", "value\tweight\r\nMaria\t1\r\n");
                break;
            case "yaml-anchor":
                source.Add("pack.yaml", Manifest.Replace("title: t", "title: &a t", StringComparison.Ordinal));
                break;
            case "path-traversal":
                source.Add("../evil.txt", "x");
                break;
            case "address-outside":
                source.Add("datasets/names.tsv", "value\tweight\n8.8.8.8\t1\n");
                break;
            case "internet-domain":
                source.Add("datasets/names.dataset.yaml", Descriptor.Replace("spec:\n", "spec:\n  semantic: internetDestinations\n", StringComparison.Ordinal));
                source.Add("datasets/names.tsv", "value\tweight\nreal-site.com\t1\n");
                break;
            case "duplicate-timezone":
                source.Add("catalogs/zones.yaml", Zones("    - { id: UTC, windowsId: UTC, posix: UTC0 }\n    - { id: UTC, windowsId: UTC, posix: UTC0 }\n"));
                break;
            case "bad-posix":
                source.Add("catalogs/zones.yaml", Zones("    - { id: Nowhere/Land, windowsId: X, posix: not-a-rule }\n"));
                break;
            case "template-unknown-path":
                source.Add("templates/set.yaml", Templates("Hello {{nope}}"));
                source.Add("templates/t.mustache", "Hello {{nope}}\n");
                break;
            case "template-malformed":
                source.Add("templates/set.yaml", Templates("Hello {{#open}}"));
                source.Add("templates/t.mustache", "Hello {{#open}}\n");
                break;
            case "grammar-missing-rule":
                source.Add("templates/g.yaml", "apiVersion: veyra/v1\nkind: Grammar\nmetadata:\n  id: sample.pack/g\nspec:\n  start: a\n  rules:\n    a:\n      - { text: \"<b>\", weight: 1 }\n");
                break;
            case "os-after-horizon":
                source.Add("catalogs/os.yaml", "apiVersion: veyra/v1\nkind: Catalog\nmetadata:\n  id: sample.pack/os\nspec:\n  type: osBuild\n  horizon: 2020-01-01\n  entries:\n    - { id: a, family: windows, product: P, edition: [Pro], displayVersion: 1, build: 1, releasedOn: 2021-01-01, sources: [x] }\n");
                break;
            case "unknown-key":
                source.Add("pack.yaml", Manifest.Replace("  title: t\n", "  title: t\n  surprise: 1\n", StringComparison.Ordinal));
                break;
            case "unknown-kind":
                source.Add("catalogs/x.yaml", "apiVersion: veyra/v1\nkind: Mystery\nmetadata:\n  id: sample.pack/x\nspec: {}\n");
                break;
            case "unknown-misconfiguration":
                source.Add("scenarios/one/scenario.yaml", "apiVersion: veyra/v1\nkind: Scenario\nmetadata:\n  id: sample.pack/one\n  title: One\nspec:\n  summary: s\n  family: f\n  difficulty: 1\n  misconfigurations:\n    - nope\n");
                source.Add("scenarios/one/questions.yaml", "apiVersion: veyra/v1\nkind: QuestionSet\nmetadata:\n  id: sample.pack/one/questions\nspec:\n  scenario: sample.pack/one\n  questions:\n    - id: Q1\n      text: \"t\"\n      answer: \"a\"\n      evidence:\n        - step\n");
                break;
            default:
                throw new ArgumentException(name);
        }

        return source;
    }

    private sealed class MemorySource : IContentSource
    {
        private readonly SortedDictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public string DisplayName => "memory";

        public void Add(string path, string text) => _files[path] = new UTF8Encoding(false).GetBytes(text);

        public void Remove(string path) => _files.Remove(path);

        public IReadOnlyList<ContentFileInfo> ListFiles() => [.. _files.Select(f => new ContentFileInfo(f.Key, f.Value.Length))];

        public Stream OpenRead(string relativePath) => new MemoryStream(_files[relativePath]);
    }
}
