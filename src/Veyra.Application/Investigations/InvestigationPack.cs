using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Veyra.Content;
using Veyra.Content.Catalog;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Application.Investigations;

/// <summary>A validated content catalog that combines the built-in pack with extra scenarios from a folder.</summary>
public sealed class InvestigationPack
{
    private readonly ContentCatalog _catalog;

    private InvestigationPack(ContentCatalog catalog)
    {
        _catalog = catalog;
    }

    /// <summary>Loads the built-in pack layered with extra scenarios from <paramref name="scenarioFolder"/>.</summary>
    /// <param name="scenarioFolder">Folder containing <c>&lt;name&gt;/scenario.yaml</c>, <c>questions.yaml</c>, and <c>answer-key.yaml</c>.</param>
    /// <returns>The loaded investigation pack.</returns>
    public static InvestigationPack Load(string scenarioFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scenarioFolder);

        var source = new LayeredScenarioContentSource(scenarioFolder);
        ContentLoadResult result = ContentLoader.Load(source, "user");
        if (result.Catalog is null)
        {
            ImmutableArray<string> errors = [.. result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())];
            throw new InvalidOperationException("The scenario pack is invalid: " + string.Join("; ", errors));
        }

        return new InvestigationPack(result.Catalog);
    }

    /// <summary>Lists all scenarios in this pack.</summary>
    /// <returns>The available scenario listings.</returns>
    public ImmutableArray<ScenarioListing> ListScenarios() => _catalog.Model.ListScenarios();

    /// <summary>Generates an investigation for the given request using this pack.</summary>
    /// <param name="request">Generation parameters.</param>
    /// <param name="cancellation">Cancellation token.</param>
    /// <returns>The generated investigation.</returns>
    public Investigation Generate(InvestigationRequest request, CancellationToken cancellation = default) =>
        InvestigationLibrary.Generate(_catalog, request, cancellation);
}

/// <summary>Serves all embedded pack files plus allowed scenario files from a user folder without replacing embedded files.</summary>
internal sealed class LayeredScenarioContentSource : IContentSource
{
    private static readonly string[] _allowedFiles = ["scenario.yaml", "questions.yaml", "answer-key.yaml"];

    private readonly EmbeddedContentSource _embedded = new();
    private readonly string _root;
    private readonly HashSet<string> _embeddedPaths;
    private readonly Dictionary<string, string> _extraFiles = new(StringComparer.Ordinal);
    private readonly List<ContentFileInfo> _files = [];

    public LayeredScenarioContentSource(string scenarioFolder)
    {
        _root = Path.GetFullPath(scenarioFolder);
        if (!Directory.Exists(_root))
        {
            throw new DirectoryNotFoundException("Scenario folder not found: " + _root);
        }

        IReadOnlyList<ContentFileInfo> embeddedFiles = _embedded.ListFiles();
        _embeddedPaths = new HashSet<string>(embeddedFiles.Count, StringComparer.Ordinal);
        foreach (ContentFileInfo file in embeddedFiles)
        {
            _embeddedPaths.Add(file.RelativePath);
            _files.Add(file);
        }

        string rootWithSeparator = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;

        foreach (string dir in Directory.EnumerateDirectories(_root))
        {
            var dirInfo = new DirectoryInfo(dir);
            if (dirInfo.LinkTarget is not null || dirInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            string scenarioName = dirInfo.Name;
            foreach (string fileName in _allowedFiles)
            {
                string filePath = Path.Combine(dir, fileName);
                var fileInfo = new FileInfo(filePath);
                if (!fileInfo.Exists || fileInfo.LinkTarget is not null || fileInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                string full = Path.GetFullPath(filePath);
                if (!full.StartsWith(rootWithSeparator, StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException("The path leaves the scenario folder: " + filePath);
                }

                string relativePath = $"scenarios/{scenarioName}/{fileName}";
                if (_embeddedPaths.Contains(relativePath))
                {
                    continue;
                }

                _extraFiles[relativePath] = full;
                _files.Add(new ContentFileInfo(relativePath, fileInfo.Length));
            }
        }

        _files.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
    }

    public string DisplayName => _root;

    public IReadOnlyList<ContentFileInfo> ListFiles() => _files;

    public Stream OpenRead(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (_embeddedPaths.Contains(relativePath))
        {
            return _embedded.OpenRead(relativePath);
        }

        if (!_extraFiles.TryGetValue(relativePath, out string? full))
        {
            throw new FileNotFoundException("Not part of the layered scenario pack: " + relativePath);
        }

        var info = new FileInfo(full);
        if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException("Refusing to open symbolic link or reparse point: " + relativePath);
        }

        return File.OpenRead(full);
    }
}
