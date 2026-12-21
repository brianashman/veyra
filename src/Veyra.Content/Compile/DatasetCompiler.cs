using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Content.Catalog;
using Veyra.Content.Model;
using Veyra.Core.Randomness;

namespace Veyra.Content.Compile;

internal static class DatasetCompiler
{
    public static void Compile(ContentLoader.Session session, ContentLoader.Compiled compiled, KindReader r, string descriptorPath, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["file", "columns", "provenance"], ["weightColumn", "limits", "semantic"]))
        {
            return;
        }

        string? file = r.Str(spec, "file");
        ContentNode provenance = spec.Get("provenance")!;
        if (r.Object(provenance, "provenance", [], ["source", "license", "retrieved", "transformation", "reviewer"]))
        {
            foreach (string field in new[] { "source", "license", "retrieved", "transformation" })
            {
                string? value = r.Str(provenance, field, required: false);
                if (string.IsNullOrWhiteSpace(value))
                {
                    r.Error(ContentDiagnosticCodes.DatasetProvenanceMissing, provenance, $"DS-1: the dataset provenance needs '{field}'.");
                }
            }
        }

        List<string> columns = [];
        List<string> types = [];
        foreach (ContentNode column in r.List(spec, "columns"))
        {
            if (r.Object(column, "column", ["name", "type"], ["values", "optional"]))
            {
                columns.Add(r.Str(column, "name") ?? string.Empty);
                types.Add(r.Str(column, "type") ?? "string");
            }
        }

        if (columns.Count == 0 || file is null)
        {
            r.Schema(spec, "A dataset needs a file and at least one column.");
            return;
        }

        string? weightColumn = r.Str(spec, "weightColumn", required: false);
        int weightIndex = weightColumn is null ? -1 : columns.IndexOf(weightColumn);
        if (weightColumn is not null && weightIndex < 0)
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, spec, "weightColumn is not a declared column: " + weightColumn);
            return;
        }

        string dataPath = descriptorPath[..(descriptorPath.LastIndexOf('/') + 1)] + file;
        string? text = session.Has(dataPath) ? session.ReadText(dataPath) : null;
        if (text is null)
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, spec, "Dataset file not found: " + dataPath);
            return;
        }

        string[] lines = text.Split('\n');
        var dataReader = new KindReader(dataPath, session.Diagnostics);
        if (lines[0] != string.Join('\t', columns))
        {
            session.Diagnostics.Add(Veyra.Core.Validation.Diagnostic.Error(ContentDiagnosticCodes.DatasetShapeInvalid, "The first line must be the header: " + string.Join('\t', columns), new Veyra.Core.Validation.DiagnosticLocation(File: dataPath, Line: 1)));
            return;
        }

        string semantic = r.Str(spec, "semantic", required: false) ?? string.Empty;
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
                Row(session, dataPath, i + 1, ContentDiagnosticCodes.DatasetShapeInvalid, $"Expected {columns.Count} cells, found {cells.Length}.");
                continue;
            }

            for (int c = 0; c < cells.Length; c++)
            {
                if (types[c] == "double" && c != weightIndex && !double.TryParse(cells[c], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    Row(session, dataPath, i + 1, ContentDiagnosticCodes.DatasetShapeInvalid, $"Column '{columns[c]}' is not a number.");
                }
            }

            if (semantic == "internetDestinations" && !cells[0].EndsWith(".example", StringComparison.Ordinal))
            {
                Row(session, dataPath, i + 1, ContentDiagnosticCodes.NameNotSynthetic, $"'{cells[0]}' is not under the reserved .example domain (synthetic data policy).");
            }

            double weight = 1;
            if (weightIndex >= 0 && (!double.TryParse(cells[weightIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out weight) || double.IsNaN(weight) || double.IsInfinity(weight) || weight < 0))
            {
                Row(session, dataPath, i + 1, ContentDiagnosticCodes.DatasetWeightsInvalid, "Weights must be finite and non-negative.");
                weight = 0;
            }

            total += weight;
            rows.Add([.. cells]);
            weights.Add(weight);
        }

        if (rows.Count == 0 || total <= 0)
        {
            Row(session, dataPath, 1, ContentDiagnosticCodes.DatasetWeightsInvalid, "A dataset needs rows and weights that are not all zero.");
            return;
        }

        _ = dataReader;
        var dataset = new ContentDataset(id, [.. columns], rows.ToImmutable(), weights.ToImmutable());
        ContentLoader.Compiled.Add(compiled.PublicDatasets, id, dataset, r, spec);
        string name = id[(id.IndexOf('/', StringComparison.Ordinal) + 1)..];
        ImmutableArray<string> values = dataset.Values;
        compiled.Lists[name] = values;
        compiled.WeightedTables[name] = new WeightedTable(values, dataset.Weights);
    }

    private static void Row(ContentLoader.Session session, string path, int line, string code, string message)
        => session.Diagnostics.Add(Veyra.Core.Validation.Diagnostic.Error(code, message, new Veyra.Core.Validation.DiagnosticLocation(File: path, Line: line)));
}
