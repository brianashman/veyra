using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Text.RegularExpressions;
using Veyra.Content.Compile;
using Veyra.Content.Locking;
using Veyra.Content.Model;
using Veyra.Content.Reading;
using Veyra.Content.Safety;
using Veyra.Content.Yaml;
using Veyra.Core.Definitions;
using Veyra.Core.Randomness;
using Veyra.Core.Text;
using Veyra.Core.Validation;

namespace Veyra.Content.Catalog;

/// <summary>
/// Reads, validates and compiles a content pack (content packs spec §10): paths, encodings, restricted YAML, schemas per kind, references,
/// dataset provenance and weights, safety lint and anti-placeholder checks. Nothing in a pack is ever executed.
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
        var session = new Session(source, effective, diagnostics);

        IReadOnlyList<ContentFileInfo> files = source.ListFiles();
        foreach (ContentFileInfo file in files)
        {
            ContentPathValidator.ValidateFilePath(file.RelativePath, diagnostics);
        }

        foreach (ContentFileInfo file in files)
        {
            string? text = session.ReadText(file.RelativePath);
            if (text is not null)
            {
                CheckPlaceholders(file.RelativePath, text, diagnostics);
                bool policyFile = SafetyLists.IsBuiltInPolicyFile(file.RelativePath, text);
                if (!policyFile)
                {
                    bool impersonationRisk = file.RelativePath.EndsWith(".mustache", StringComparison.Ordinal) || file.RelativePath.StartsWith("templates/", StringComparison.Ordinal);
                    diagnostics.AddRange(SafetyLint.Scan(text, LintStage.Pack, new DiagnosticLocation(File: file.RelativePath), impersonationRisk));
                }
            }
        }

        if (HasErrors(diagnostics))
        {
            return new ContentLoadResult(null, [.. diagnostics]);
        }

        // Manifest.
        string packId = "(unknown)";
        string version = string.Empty;
        string title = string.Empty;
        ContentNode? manifest = session.ReadNode("pack.yaml");
        if (manifest is not null)
        {
            var r = new KindReader("pack.yaml", diagnostics);
            if (KindCompilers.Envelope(r, manifest, "ContentPack", out string id, out ContentNode spec) && manifest.Get("kind")?.StringValue == "ContentPack")
            {
                ContentNode metadata = manifest.Get("metadata")!;
                packId = id;
                version = r.Str(metadata, "version") ?? string.Empty;
                title = r.Str(metadata, "title") ?? string.Empty;
                if (!PackIdPattern().IsMatch(packId))
                {
                    r.Error(ContentDiagnosticCodes.ManifestInvalid, metadata, "metadata.id must match ^[a-z0-9]+(\\.[a-z0-9-]+)+$.");
                }

                if (!SemVerPattern().IsMatch(version))
                {
                    r.Error(ContentDiagnosticCodes.ManifestInvalid, metadata, "metadata.version must be a semantic version.");
                }

                r.Object(spec, "spec", ["requires"], ["dependencies", "overrides", "attributions", "locales"]);
            }
            else if (manifest.Get("kind")?.StringValue != "ContentPack")
            {
                r.Error(ContentDiagnosticCodes.UnknownKind, manifest, "pack.yaml must be kind ContentPack.");
            }
        }

        var compiled = new Compiled(packId);
        List<string> paths = [];
        foreach (ContentFileInfo file in files)
        {
            paths.Add(file.RelativePath);
        }

        paths.Sort(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            if (!path.EndsWith(".yaml", StringComparison.Ordinal) || path == "pack.yaml")
            {
                continue;
            }

            ContentNode? root = session.ReadNode(path);
            if (root is not null)
            {
                Dispatch(session, compiled, path, root, packId);
            }
        }

        compiled.Link(diagnostics);
        if (HasErrors(diagnostics))
        {
            return new ContentLoadResult(null, [.. diagnostics]);
        }

        string digest = PackDigestCalculator.ComputeDigest(source);
        ContentModel model = new(packId, version, digest, compiled.ToParts());
        var catalog = new ContentCatalog(packId, version, title, digest, packSource, compiled.PublicDatasets, [.. compiled.Misconfigurations], [.. compiled.ScenarioDescriptions()], model);
        return new ContentLoadResult(catalog, [.. diagnostics]);
    }

    private static void Dispatch(Session session, Compiled compiled, string path, ContentNode root, string packId)
    {
        var r = new KindReader(path, session.Diagnostics);
        string kind = root.Get("kind")?.StringValue ?? string.Empty;
        if (!KindCompilers.Envelope(r, root, kind, out string id, out ContentNode spec))
        {
            return;
        }

        if (root.Get("apiVersion")?.StringValue != "veyra/v1")
        {
            r.Error(ContentDiagnosticCodes.UnknownKind, root, "Unsupported apiVersion; expected veyra/v1.");
            return;
        }

        if (!id.StartsWith(packId + "/", StringComparison.Ordinal))
        {
            r.Error(ContentDiagnosticCodes.SchemaViolation, root.Get("metadata"), $"The id '{id}' must start with the pack id '{packId}/'.");
            return;
        }

        switch (kind)
        {
            case "Dataset":
                DatasetCompiler.Compile(session, compiled, r, path, id, spec);
                break;
            case "MisconfigurationCatalog":
                MisconfigurationCompiler.Compile(r, spec, compiled);
                break;
            case "TimeZoneCatalog":
                foreach (TimeZoneEntry zone in KindCompilers.TimeZones(r, spec))
                {
                    ContentLoader.Compiled.Add(compiled.TimeZones, zone.Id, zone, r, root);
                }

                break;
            case "HolidayCalendar":
                if (KindCompilers.Holidays(r, id, spec) is { } calendar)
                {
                    ContentLoader.Compiled.Add(compiled.Holidays, id, calendar, r, root);
                }

                break;
            case "Catalog":
                if (spec.Get("type")?.StringValue == "safety")
                {
                    KindCompilers.SafetyCatalog(r, spec);
                }
                else if (KindCompilers.OsBuilds(r, id, spec) is { } osCatalog)
                {
                    ContentLoader.Compiled.Add(compiled.OsCatalogs, id, osCatalog, r, root);
                }

                break;
            case "AttackCatalog":
                if (KindCompilers.Attack(r, spec) is { } attack)
                {
                    ContentLoader.Compiled.Add(compiled.AttackCatalogs, attack.Version, attack, r, root);
                }

                break;
            case "ActivityProfile":
                if (KindCompilers.Activity(r, id, spec) is { } activity)
                {
                    ContentLoader.Compiled.Add(compiled.ActivityProfiles, id, activity, r, root);
                }

                break;
            case "Grammar":
                if (KindCompilers.GrammarKind(r, id, spec) is { } grammar)
                {
                    ContentLoader.Compiled.Add(compiled.Grammars, id, grammar, r, root);
                }

                break;
            case "TemplateSet":
                if (KindCompilers.Templates(r, id, spec, file => session.ReadTemplate(file)) is { } templates)
                {
                    ContentLoader.Compiled.Add(compiled.TemplateSets, id, templates, r, root);
                }

                break;
            default:
                if (!compiled.TryDispatchPhase2(session, r, kind, id, spec, root))
                {
                    r.Error(ContentDiagnosticCodes.UnknownKind, root.Get("kind"), $"Unknown content kind '{kind}'.");
                }

                break;
        }
    }

    private static bool HasErrors(List<Diagnostic> diagnostics) => diagnostics.Exists(d => d.Severity == DiagnosticSeverity.Error);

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

    /// <summary>Reading state shared by the compilers.</summary>
    internal sealed class Session
    {
        private readonly IContentSource _source;
        private readonly ContentLimits _limits;
        private readonly HashSet<string> _paths = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

        public Session(IContentSource source, ContentLimits limits, List<Diagnostic> diagnostics)
        {
            _source = source;
            _limits = limits;
            Diagnostics = diagnostics;
            foreach (ContentFileInfo file in source.ListFiles())
            {
                _paths.Add(file.RelativePath);
            }
        }

        public List<Diagnostic> Diagnostics { get; }

        public bool Has(string path) => _paths.Contains(path);

        public string? ReadText(string path)
        {
            if (_texts.TryGetValue(path, out string? cached))
            {
                return cached;
            }

            using Stream stream = _source.OpenRead(path);
            var location = new DiagnosticLocation(File: path);
            long max = path.EndsWith(".tsv", StringComparison.Ordinal) ? _limits.MaxDatasetFileBytes : _limits.MaxYamlFileBytes;
            if (!ContentTextValidator.TryReadBoundedBytes(stream, max, location, out byte[] bytes, Diagnostics))
            {
                return null;
            }

            if (!ContentTextValidator.TryDecodeStrictUtf8Lf(bytes, location, Diagnostics, out string? text) || text is null)
            {
                return null;
            }

            _texts[path] = text;
            return text;
        }

        public string? ReadTemplate(string path) => Has(path) ? ReadText(path) : null;

        public ContentNode? ReadNode(string path)
        {
            if (!Has(path))
            {
                Diagnostics.Add(Diagnostic.Error(ContentDiagnosticCodes.ReferenceNotFound, "File not found: " + path, new DiagnosticLocation(File: path)));
                return null;
            }

            string? text = ReadText(path);
            if (text is null)
            {
                return null;
            }

            YamlParseResult result = RestrictedYamlParser.ParseText(text, path, limits: _limits);
            Diagnostics.AddRange(result.Diagnostics);
            return result.Root is null || result.HasErrors ? null : ContentNode.FromYaml(result.Root);
        }
    }

    /// <summary>Everything compiled so far, and the cross-reference checks.</summary>
    internal sealed partial class Compiled
    {
        public Compiled(string packId) => PackId = packId;

        public string PackId { get; }

        public Dictionary<string, TimeZoneEntry> TimeZones { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HolidayCalendar> Holidays { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, OsBuildCatalog> OsCatalogs { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, AttackCatalog> AttackCatalogs { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ActivityProfile> ActivityProfiles { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Grammar> Grammars { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, TemplateSet> TemplateSets { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, SensorProfile> SensorProfiles { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, SensorPosture> SensorPostures { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, PlatformProfile> PlatformProfiles { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, BehaviorProfile> BehaviorProfiles { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, EnvironmentBlueprint> Blueprints { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ContentDataset> PublicDatasets { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, WeightedTable> WeightedTables { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ImmutableArray<string>> Lists { get; } = new(StringComparer.Ordinal);

        public List<MisconfigurationKind> Misconfigurations { get; } = [];

        public static void Add<T>(Dictionary<string, T> target, string key, T value, KindReader reader, ContentNode at)
        {
            if (!target.TryAdd(key, value))
            {
                reader.Error(ContentDiagnosticCodes.DuplicateId, at, "Duplicate content id: " + key);
            }
        }

        public ContentModelParts ToParts() => BuildParts();
    }
}
