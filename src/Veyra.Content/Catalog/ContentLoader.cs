using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Veyra.Content.Locking;
using Veyra.Content.Reading;
using Veyra.Content.Yaml;
using Veyra.Core.Validation;

namespace Veyra.Content.Catalog;

/// <summary>
/// Reads, validates and compiles a content pack: manifest, datasets with provenance, a misconfiguration catalog, scenario
/// descriptions and question sets (content packs spec §10, Phase 1 subset). Never executes anything from the pack.
/// </summary>
public static partial class ContentLoader
{
    private static readonly string[] _bannedPhrases = ["lorem ipsum", "john doe", "jane doe", "test123", "example corp", "<insert"];
    private static readonly string[] _bannedWords = ["foo", "bar", "asdf", "acme", "todo"];

    /// <summary>Loads one pack.</summary>
    /// <param name="source">The pack files.</param>
    /// <param name="packSource">Source label recorded in the lock: <c>builtin</c>, <c>user</c> or <c>cli</c>.</param>
    /// <param name="limits">Limits; <see cref="ContentLimits.Default"/> when null.</param>
    /// <returns>The catalog (null on any error) and the diagnostics.</returns>
    public static ContentLoadResult Load(IContentSource source, string packSource, ContentLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ContentLimits effective = limits ?? ContentLimits.Default;
        List<Diagnostic> diagnostics = [];
        var context = new LoadContext(source, effective, diagnostics);

        IReadOnlyList<ContentFileInfo> files = source.ListFiles();
        foreach (ContentFileInfo file in files)
        {
            ContentPathValidator.ValidateFilePath(file.RelativePath, diagnostics);
        }

        // Every file must be strict UTF-8 with LF (VY1405) except nothing: all Phase 1 pack files are text.
        foreach (ContentFileInfo file in files)
        {
            string? text = context.ReadText(file.RelativePath);
            if (text is not null)
            {
                CheckPlaceholders(file.RelativePath, text, diagnostics);
            }
        }

        if (diagnostics.Exists(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new ContentLoadResult(null, [.. diagnostics]);
        }

        YamlMapping? manifest = context.ReadYaml("pack.yaml", "ContentPack");
        string packId = "(unknown)";
        string version = string.Empty;
        string title = string.Empty;
        if (manifest is not null)
        {
            YamlMapping metadata = context.Map(manifest, "metadata", "pack.yaml");
            packId = context.Str(metadata, "id", "pack.yaml") ?? packId;
            version = context.Str(metadata, "version", "pack.yaml") ?? string.Empty;
            title = context.Str(metadata, "title", "pack.yaml") ?? string.Empty;
            if (!PackIdPattern().IsMatch(packId))
            {
                context.Error(ContentDiagnosticCodes.ManifestInvalid, "pack.yaml", metadata, "metadata.id must match ^[a-z0-9]+(\\.[a-z0-9-]+)+$.");
            }

            if (!SemVerPattern().IsMatch(version))
            {
                context.Error(ContentDiagnosticCodes.ManifestInvalid, "pack.yaml", metadata, "metadata.version must be a semantic version.");
            }
        }

        Dictionary<string, ContentDataset> datasets = new(StringComparer.Ordinal);
        List<string> sortedPaths = [];
        foreach (ContentFileInfo file in files)
        {
            sortedPaths.Add(file.RelativePath);
        }

        sortedPaths.Sort(StringComparer.Ordinal);
        foreach (string path in sortedPaths)
        {
            if (path.StartsWith("datasets/", StringComparison.Ordinal) && path.EndsWith(".dataset.yaml", StringComparison.Ordinal))
            {
                ContentDataset? dataset = LoadDataset(context, path, packId);
                if (dataset is not null)
                {
                    datasets[dataset.Id] = dataset;
                }
            }
        }

        ImmutableArray<MisconfigurationKind> misconfigurations = LoadMisconfigurations(context, sortedPaths);
        HashSet<string> misconfigurationIds = [];
        foreach (MisconfigurationKind kind in misconfigurations)
        {
            misconfigurationIds.Add(kind.Id);
        }

        List<ScenarioDescription> scenarios = [];
        foreach (string path in sortedPaths)
        {
            if (path.StartsWith("scenarios/", StringComparison.Ordinal) && path.EndsWith("/scenario.yaml", StringComparison.Ordinal))
            {
                ScenarioDescription? scenario = LoadScenario(context, path, packId, misconfigurationIds);
                if (scenario is not null)
                {
                    scenarios.Add(scenario);
                }
            }
        }

        scenarios.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        if (diagnostics.Exists(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new ContentLoadResult(null, [.. diagnostics]);
        }

        string digest = PackDigestCalculator.ComputeDigest(source);
        var catalog = new ContentCatalog(packId, version, title, digest, packSource, datasets, misconfigurations, [.. scenarios]);
        return new ContentLoadResult(catalog, [.. diagnostics]);
    }

    private static ContentDataset? LoadDataset(LoadContext context, string descriptorPath, string packId)
    {
        YamlMapping? root = context.ReadYaml(descriptorPath, "Dataset");
        if (root is null)
        {
            return null;
        }

        YamlMapping metadata = context.Map(root, "metadata", descriptorPath);
        YamlMapping spec = context.Map(root, "spec", descriptorPath);
        string? id = context.Str(metadata, "id", descriptorPath);
        string? file = context.Str(spec, "file", descriptorPath);
        if (id is null || file is null)
        {
            return null;
        }

        if (!id.StartsWith(packId + "/", StringComparison.Ordinal))
        {
            context.Error(ContentDiagnosticCodes.SchemaViolation, descriptorPath, metadata, "Dataset id must start with the pack id: " + id);
        }

        YamlMapping provenance = context.Map(spec, "provenance", descriptorPath);
        foreach (string field in new[] { "source", "license", "retrieved", "transformation" })
        {
            if (string.IsNullOrWhiteSpace(context.Str(provenance, field, descriptorPath, ContentDiagnosticCodes.DatasetProvenanceMissing)))
            {
                continue;
            }
        }

        List<string> columns = [];
        List<string> types = [];
        if (spec.TryGetValue("columns", out YamlValue? columnsValue) && columnsValue is YamlSequence columnSequence)
        {
            foreach (YamlValue item in columnSequence.Items)
            {
                if (item is YamlMapping column)
                {
                    columns.Add(context.Str(column, "name", descriptorPath) ?? string.Empty);
                    types.Add(context.Str(column, "type", descriptorPath) ?? "string");
                }
            }
        }

        if (columns.Count == 0)
        {
            context.Error(ContentDiagnosticCodes.SchemaViolation, descriptorPath, spec, "A dataset needs at least one column.");
            return null;
        }

        string? weightColumn = spec.TryGetValue("weightColumn", out YamlValue? wc) && wc is YamlScalar ws ? ws.Value : null;
        int weightIndex = weightColumn is null ? -1 : columns.IndexOf(weightColumn);
        if (weightColumn is not null && weightIndex < 0)
        {
            context.Error(ContentDiagnosticCodes.ReferenceNotFound, descriptorPath, spec, "weightColumn is not a declared column: " + weightColumn);
            return null;
        }

        string directory = descriptorPath[..(descriptorPath.LastIndexOf('/') + 1)];
        string dataPath = directory + file;
        string? text = context.Has(dataPath) ? context.ReadText(dataPath) : null;
        if (text is null)
        {
            context.Error(ContentDiagnosticCodes.ReferenceNotFound, descriptorPath, spec, "Dataset file not found: " + dataPath);
            return null;
        }

        string[] lines = text.Split('\n');
        if (lines.Length < 2 || lines[0] != string.Join('\t', columns))
        {
            context.ErrorAt(ContentDiagnosticCodes.DatasetShapeInvalid, dataPath, 1, "The first line must be the header: " + string.Join('\t', columns));
            return null;
        }

        ImmutableArray<ImmutableArray<string>>.Builder rows = ImmutableArray.CreateBuilder<ImmutableArray<string>>();
        ImmutableArray<double>.Builder weights = ImmutableArray.CreateBuilder<double>();
        double total = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0)
            {
                continue;
            }

            string[] cells = lines[i].Split('\t');
            if (cells.Length != columns.Count)
            {
                context.ErrorAt(ContentDiagnosticCodes.DatasetShapeInvalid, dataPath, i + 1, $"Expected {columns.Count} cells, found {cells.Length}.");
                continue;
            }

            for (int c = 0; c < cells.Length; c++)
            {
                if (types[c] == "double" && c != weightIndex && !double.TryParse(cells[c], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    context.ErrorAt(ContentDiagnosticCodes.DatasetShapeInvalid, dataPath, i + 1, $"Column '{columns[c]}' is not a number.");
                }
            }

            double weight = 1;
            if (weightIndex >= 0 && (!double.TryParse(cells[weightIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out weight) || double.IsNaN(weight) || double.IsInfinity(weight) || weight < 0))
            {
                context.ErrorAt(ContentDiagnosticCodes.DatasetWeightsInvalid, dataPath, i + 1, "Weights must be finite and non-negative.");
                weight = 0;
            }

            total += weight;
            rows.Add([.. cells]);
            weights.Add(weight);
        }

        if (rows.Count == 0 || total <= 0)
        {
            context.ErrorAt(ContentDiagnosticCodes.DatasetWeightsInvalid, dataPath, 1, "A dataset needs rows and weights that are not all zero.");
            return null;
        }

        return new ContentDataset(id, [.. columns], rows.ToImmutable(), weights.ToImmutable());
    }

    private static ImmutableArray<MisconfigurationKind> LoadMisconfigurations(LoadContext context, List<string> paths)
    {
        ImmutableArray<MisconfigurationKind>.Builder list = ImmutableArray.CreateBuilder<MisconfigurationKind>();
        foreach (string path in paths)
        {
            if (!path.StartsWith("catalogs/", StringComparison.Ordinal) || !path.EndsWith(".yaml", StringComparison.Ordinal))
            {
                continue;
            }

            YamlMapping? root = context.ReadYaml(path, "MisconfigurationCatalog");
            if (root is null)
            {
                continue;
            }

            YamlMapping spec = context.Map(root, "spec", path);
            if (spec.TryGetValue("entries", out YamlValue? entries) && entries is YamlSequence sequence)
            {
                foreach (YamlValue item in sequence.Items)
                {
                    if (item is YamlMapping entry)
                    {
                        list.Add(new MisconfigurationKind(
                            context.Str(entry, "id", path) ?? string.Empty,
                            context.Str(entry, "severity", path) ?? string.Empty,
                            context.Str(entry, "description", path) ?? string.Empty,
                            context.Str(entry, "evidence", path) ?? string.Empty,
                            context.Str(entry, "remediation", path) ?? string.Empty));
                    }
                }
            }
        }

        return list.ToImmutable();
    }

    private static ScenarioDescription? LoadScenario(LoadContext context, string path, string packId, HashSet<string> misconfigurationIds)
    {
        YamlMapping? root = context.ReadYaml(path, "Scenario");
        if (root is null)
        {
            return null;
        }

        YamlMapping metadata = context.Map(root, "metadata", path);
        YamlMapping spec = context.Map(root, "spec", path);
        string? id = context.Str(metadata, "id", path);
        if (id is null || !id.StartsWith(packId + "/", StringComparison.Ordinal))
        {
            context.Error(ContentDiagnosticCodes.SchemaViolation, path, metadata, "Scenario id must start with the pack id.");
            return null;
        }

        string name = id[(packId.Length + 1)..];
        string directory = path[..(path.LastIndexOf('/') + 1)];
        List<string> misconfigurations = [];
        if (spec.TryGetValue("misconfigurations", out YamlValue? mc) && mc is YamlSequence mcs)
        {
            foreach (YamlValue item in mcs.Items)
            {
                if (item is YamlScalar scalar)
                {
                    if (!misconfigurationIds.Contains(scalar.Value))
                    {
                        context.Error(ContentDiagnosticCodes.ReferenceNotFound, path, item, "Unknown misconfiguration: " + scalar.Value);
                    }

                    misconfigurations.Add(scalar.Value);
                }
            }
        }

        int difficulty = int.TryParse(context.Str(spec, "difficulty", path), NumberStyles.None, CultureInfo.InvariantCulture, out int d) ? d : 1;
        ImmutableArray<QuestionTemplate>.Builder questions = ImmutableArray.CreateBuilder<QuestionTemplate>();
        string questionsPath = directory + "questions.yaml";
        if (context.Has(questionsPath))
        {
            YamlMapping? qroot = context.ReadYaml(questionsPath, "QuestionSet");
            if (qroot is not null)
            {
                YamlMapping qspec = context.Map(qroot, "spec", questionsPath);
                if (context.Str(qspec, "scenario", questionsPath) != id)
                {
                    context.Error(ContentDiagnosticCodes.ReferenceNotFound, questionsPath, qspec, "The question set does not reference this scenario.");
                }

                if (qspec.TryGetValue("questions", out YamlValue? qs) && qs is YamlSequence qseq)
                {
                    foreach (YamlValue item in qseq.Items)
                    {
                        if (item is YamlMapping q)
                        {
                            List<string> evidence = [];
                            if (q.TryGetValue("evidence", out YamlValue? ev) && ev is YamlSequence evs)
                            {
                                foreach (YamlValue e in evs.Items)
                                {
                                    if (e is YamlScalar es)
                                    {
                                        evidence.Add(es.Value);
                                    }
                                }
                            }

                            questions.Add(new QuestionTemplate(
                                context.Str(q, "id", questionsPath) ?? string.Empty,
                                context.Str(q, "text", questionsPath) ?? string.Empty,
                                context.Str(q, "answer", questionsPath) ?? string.Empty,
                                [.. evidence]));
                        }
                    }
                }
            }
        }
        else
        {
            context.Error(ContentDiagnosticCodes.ReferenceNotFound, path, spec, "Missing " + questionsPath);
        }

        return new ScenarioDescription(
            id,
            name,
            context.Str(metadata, "title", path) ?? name,
            context.Str(spec, "summary", path) ?? string.Empty,
            context.Str(spec, "family", path) ?? string.Empty,
            d,
            [.. misconfigurations],
            questions.ToImmutable());
    }

    private static void CheckPlaceholders(string path, string text, List<Diagnostic> diagnostics)
    {
        string lower = text.ToLowerInvariant();
        foreach (string phrase in _bannedPhrases)
        {
            int index = lower.IndexOf(phrase, StringComparison.Ordinal);
            if (index >= 0)
            {
                diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.PlaceholderVocabulary, "Banned placeholder text: " + phrase, new DiagnosticLocation(File: path, Line: LineOf(lower, index)), "Replace it with specific, realistic content."));
            }
        }

        foreach (Match match in WordPattern().Matches(lower))
        {
            if (Array.IndexOf(_bannedWords, match.Value) >= 0)
            {
                diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.PlaceholderVocabulary, "Banned placeholder word: " + match.Value, new DiagnosticLocation(File: path, Line: LineOf(lower, match.Index)), "Replace it with specific, realistic content."));
            }
        }
    }

    private static int LineOf(string text, int index)
    {
        int line = 1;
        for (int i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    [GeneratedRegex("^[a-z0-9]+(\\.[a-z0-9-]+)+$")]
    private static partial Regex PackIdPattern();

    [GeneratedRegex("^[0-9]+\\.[0-9]+\\.[0-9]+(-[0-9A-Za-z.-]+)?$")]
    private static partial Regex SemVerPattern();

    [GeneratedRegex("[a-z0-9_<]+")]
    private static partial Regex WordPattern();

    private sealed class LoadContext
    {
        private readonly IContentSource _source;
        private readonly ContentLimits _limits;
        private readonly List<Diagnostic> _diagnostics;
        private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

        public LoadContext(IContentSource source, ContentLimits limits, List<Diagnostic> diagnostics)
        {
            _source = source;
            _limits = limits;
            _diagnostics = diagnostics;
            foreach (ContentFileInfo file in source.ListFiles())
            {
                _paths.Add(file.RelativePath);
            }
        }

        public bool Has(string path) => _paths.Contains(path);

        public string? ReadText(string path)
        {
            using Stream stream = _source.OpenRead(path);
            var location = new DiagnosticLocation(File: path);
            long max = path.EndsWith(".tsv", StringComparison.Ordinal) ? _limits.MaxDatasetFileBytes : _limits.MaxYamlFileBytes;
            if (!ContentTextValidator.TryReadBoundedBytes(stream, max, location, out byte[] bytes, _diagnostics))
            {
                return null;
            }

            return ContentTextValidator.TryDecodeStrictUtf8Lf(bytes, location, _diagnostics, out string? text) ? text : null;
        }

        public YamlMapping? ReadYaml(string path, string expectedKind)
        {
            if (!Has(path))
            {
                Error(ContentDiagnosticCodes.ReferenceNotFound, path, null, "File not found: " + path);
                return null;
            }

            using Stream stream = _source.OpenRead(path);
            if (!ContentTextValidator.TryReadBoundedBytes(stream, _limits.MaxYamlFileBytes, new DiagnosticLocation(File: path), out byte[] bytes, _diagnostics))
            {
                return null;
            }

            YamlParseResult result = RestrictedYamlParser.Parse(bytes, path, limits: _limits);
            _diagnostics.AddRange(result.Diagnostics);
            if (result.Root is not YamlMapping root || result.HasErrors)
            {
                return null;
            }

            string? kind = Str(root, "kind", path);
            if (kind != expectedKind)
            {
                Error(ContentDiagnosticCodes.UnknownKind, path, root, $"Expected kind {expectedKind}, found {kind}.");
                return null;
            }

            if (Str(root, "apiVersion", path) != "veyra/v1")
            {
                Error(ContentDiagnosticCodes.UnknownKind, path, root, "Unsupported apiVersion; expected veyra/v1.");
                return null;
            }

            return root;
        }

        public YamlMapping Map(YamlMapping parent, string key, string path)
        {
            if (parent.TryGetValue(key, out YamlValue? value) && value is YamlMapping mapping)
            {
                return mapping;
            }

            Error(ContentDiagnosticCodes.SchemaViolation, path, parent, $"Missing mapping '{key}'.");
            return new YamlMapping([], parent.Position);
        }

        public string? Str(YamlMapping parent, string key, string path, string code = ContentDiagnosticCodes.SchemaViolation)
        {
            if (parent.TryGetValue(key, out YamlValue? value) && value is YamlScalar scalar && scalar.Value.Length > 0)
            {
                return scalar.Value;
            }

            Error(code, path, parent, $"Missing or empty field '{key}'.");
            return null;
        }

        public void Error(string code, string path, YamlValue? at, string message)
        {
            DiagnosticLocation location = at is null ? new DiagnosticLocation(File: path) : new DiagnosticLocation(File: path, Line: at.Position.Line, Column: at.Position.Column);
            _diagnostics.Add(Diagnostic.Error(code, message, location));
        }

        public void ErrorAt(string code, string path, int line, string message)
            => _diagnostics.Add(Diagnostic.Error(code, message, new DiagnosticLocation(File: path, Line: line)));
    }
}
