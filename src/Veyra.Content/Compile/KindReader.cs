using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Content.Model;
using Veyra.Core.Definitions;
using Veyra.Core.Validation;

namespace Veyra.Content.Compile;

/// <summary>Reads a content document with schema checks and located diagnostics. Unknown keys are errors (additionalProperties false).</summary>
internal sealed class KindReader
{
    private readonly List<Diagnostic> _diagnostics;

    public KindReader(string file, List<Diagnostic> diagnostics)
    {
        File = file;
        _diagnostics = diagnostics;
    }

    public string File { get; }

    public void Error(string code, ContentNode? at, string message, string? hint = null)
    {
        DiagnosticLocation location = at is { Position.Line: > 0 } ? new DiagnosticLocation(File: File, Line: at.Position.Line, Column: at.Position.Column) : new DiagnosticLocation(File: File);
        _diagnostics.Add(Diagnostic.Error(code, message, location, hint));
    }

    public void Schema(ContentNode? at, string message) => Error(ContentDiagnosticCodes.SchemaViolation, at, message);

    /// <summary>Checks that a node is an object with only the allowed keys and all required keys.</summary>
    public bool Object(ContentNode? node, string what, string[] required, string[] optional)
    {
        if (node is not { Kind: NodeKind.Mapping })
        {
            Schema(node, what + " must be a mapping.");
            return false;
        }

        bool ok = true;
        foreach (KeyValuePair<string, ContentNode> member in node.Members)
        {
            if (Array.IndexOf(required, member.Key) < 0 && Array.IndexOf(optional, member.Key) < 0)
            {
                Schema(member.Value, $"Unknown field '{member.Key}' in {what}.");
                ok = false;
            }
        }

        foreach (string key in required)
        {
            if (node.Get(key) is null)
            {
                Schema(node, $"Missing required field '{key}' in {what}.");
                ok = false;
            }
        }

        return ok;
    }

    public string? Str(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return null;
        }

        if (value.Kind == NodeKind.Text)
        {
            return value.StringValue;
        }

        if (value.Kind is NodeKind.Whole or NodeKind.Number or NodeKind.Bool)
        {
            return ScalarText(value);
        }

        Schema(value, $"Field '{key}' must be text.");
        return null;
    }

    public int? Int(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return null;
        }

        if (value.Kind == NodeKind.Whole && value.IntegerValue is >= int.MinValue and <= int.MaxValue)
        {
            return (int)value.IntegerValue;
        }

        Schema(value, $"Field '{key}' must be an integer.");
        return null;
    }

    public double? Double(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return null;
        }

        if (value.Kind is NodeKind.Whole or NodeKind.Number)
        {
            return value.NumberValue;
        }

        Schema(value, $"Field '{key}' must be a number.");
        return null;
    }

    public bool? Bool(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return null;
        }

        if (value.Kind == NodeKind.Bool)
        {
            return value.BoolValue;
        }

        Schema(value, $"Field '{key}' must be true or false.");
        return null;
    }

    public DateOnly? Date(ContentNode node, string key, bool required = true)
    {
        string? text = Str(node, key, required);
        if (text is null)
        {
            return null;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            return date;
        }

        Schema(node.Get(key), $"Field '{key}' must be a date like 2026-12-31.");
        return null;
    }

    public ImmutableArray<string> StringList(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return [];
        }

        if (value.Kind == NodeKind.Null)
        {
            return [];
        }

        if (value.Kind != NodeKind.Array)
        {
            Schema(value, $"Field '{key}' must be a list.");
            return [];
        }

        ImmutableArray<string>.Builder list = ImmutableArray.CreateBuilder<string>();
        foreach (ContentNode item in value.Items)
        {
            if (item.Kind == NodeKind.Text || item.Kind is NodeKind.Whole or NodeKind.Number)
            {
                list.Add(ScalarText(item));
            }
            else
            {
                Schema(item, $"Items of '{key}' must be text.");
            }
        }

        return list.ToImmutable();
    }

    public ImmutableArray<ContentNode> List(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return [];
        }

        if (value.Kind == NodeKind.Null)
        {
            return [];
        }

        if (value.Kind != NodeKind.Array)
        {
            Schema(value, $"Field '{key}' must be a list.");
            return [];
        }

        return value.Items;
    }

    /// <summary>Reads a distribution: a plain quantity (number, duration, time of day) or <c>{ dist: ..., ... }</c>.</summary>
    public Distribution? Dist(ContentNode node, string key, bool required = true)
    {
        ContentNode? value = node.Get(key);
        if (value is null)
        {
            if (required)
            {
                Schema(node, $"Missing required field '{key}'.");
            }

            return null;
        }

        return DistOf(value, key);
    }

    public Distribution? DistOf(ContentNode value, string what)
    {
        if (value.Kind is NodeKind.Whole or NodeKind.Number)
        {
            return Distribution.Fixed(value.NumberValue);
        }

        if (value.Kind == NodeKind.Text)
        {
            if (ValueParsers.TryParseQuantity(value.StringValue, out double quantity))
            {
                return Distribution.Fixed(quantity);
            }

            Schema(value, $"'{what}' is not a number, ISO 8601 duration or HH:mm time.");
            return null;
        }

        if (value.Kind != NodeKind.Mapping)
        {
            Schema(value, $"'{what}' must be a quantity or a distribution mapping.");
            return null;
        }

        string? kind = Str(value, "dist");
        double? Quantity(string name, bool required = true)
        {
            ContentNode? member = value.Get(name);
            if (member is null)
            {
                if (required)
                {
                    Schema(value, $"Distribution '{kind}' needs '{name}'.");
                }

                return null;
            }

            if (member.Kind is NodeKind.Whole or NodeKind.Number)
            {
                return member.NumberValue;
            }

            if (member.Kind == NodeKind.Text && ValueParsers.TryParseQuantity(member.StringValue, out double q))
            {
                return q;
            }

            Schema(member, $"'{name}' must be a number, duration or HH:mm time.");
            return null;
        }

        switch (kind)
        {
            case "fixed" when Quantity("value") is { } v:
                return Distribution.Fixed(v);
            case "uniform" when Quantity("min") is { } lo && Quantity("max") is { } hi:
                return Distribution.Uniform(lo, hi);
            case "normal" when Quantity("mean") is { } m && Quantity("stddev") is { } sd:
                return Distribution.Normal(m, sd);
            case "truncatedNormal" when Quantity("mean") is { } m2 && Quantity("stddev") is { } sd2 && Quantity("min") is { } lo2 && Quantity("max") is { } hi2:
                return Distribution.TruncatedNormal(m2, sd2, lo2, hi2);
            case "lognormal" when Quantity("median") is { } med && Quantity("sigma") is { } sigma:
                return Distribution.LogNormal(med, sigma);
            case "exponential" when Quantity("mean") is { } mean:
                return Distribution.Exponential(mean);
            case "poisson" when Quantity("lambda") is { } lambda:
                return Distribution.Poisson(lambda);
            case null:
                return null;
            case "fixed" or "uniform" or "normal" or "truncatedNormal" or "lognormal" or "exponential" or "poisson":
                return null;
            default:
                Schema(value, $"Unknown distribution '{kind}'.");
                return null;
        }
    }

    private static string ScalarText(ContentNode node) => node.Kind switch
    {
        NodeKind.Text => node.StringValue,
        NodeKind.Whole => node.IntegerValue.ToString(CultureInfo.InvariantCulture),
        NodeKind.Number => node.NumberValue.ToString("R", CultureInfo.InvariantCulture),
        NodeKind.Bool => node.BoolValue ? "true" : "false",
        _ => string.Empty,
    };
}
