using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Veyra.Content.Model;
using Veyra.Core.Definitions;
using Veyra.Core.Text;

namespace Veyra.Content.Compile;

/// <summary>Compilers from document trees to Core definitions, one per content kind.</summary>
internal static class KindCompilers
{
    private static readonly string[] _envelopeKeys = ["apiVersion", "kind", "metadata", "spec"];

    /// <summary>Checks the common envelope and returns the metadata id and the spec node.</summary>
    public static bool Envelope(KindReader r, ContentNode root, string kind, out string id, out ContentNode spec)
    {
        id = string.Empty;
        spec = root;
        if (!r.Object(root, "document", _envelopeKeys, []))
        {
            return false;
        }

        ContentNode metadata = root.Get("metadata")!;
        if (!r.Object(metadata, "metadata", ["id"], ["description", "title", "version", "scenario", "authors", "license", "summary", "tags"]))
        {
            return false;
        }

        id = r.Str(metadata, "id") ?? string.Empty;
        spec = root.Get("spec")!;
        return id.Length > 0 && spec.Kind == NodeKind.Mapping;
    }

    public static TimeZoneEntry[] TimeZones(KindReader r, ContentNode spec)
    {
        List<TimeZoneEntry> zones = [];
        if (!r.Object(spec, "spec", ["zones"], []))
        {
            return [];
        }

        foreach (ContentNode zone in r.List(spec, "zones"))
        {
            if (r.Object(zone, "zone", ["id", "windowsId", "posix"], []))
            {
                string? id = r.Str(zone, "id");
                string? windowsId = r.Str(zone, "windowsId");
                string? posix = r.Str(zone, "posix");
                if (id is not null && windowsId is not null && posix is not null)
                {
                    try
                    {
                        _ = Veyra.Core.Time.TimeZoneRules.FromPosix(new Veyra.Core.Time.TimeZoneId(id), posix);
                        zones.Add(new TimeZoneEntry(id, windowsId, posix));
                    }
                    catch (ArgumentException)
                    {
                        r.Schema(zone, "The POSIX rule is not valid: " + posix);
                    }
                    catch (FormatException)
                    {
                        r.Schema(zone, "The POSIX rule is not valid: " + posix);
                    }
                }
            }
        }

        return [.. zones];
    }

    public static HolidayCalendar? Holidays(KindReader r, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["region", "holidays"], []))
        {
            return null;
        }

        string region = r.Str(spec, "region") ?? string.Empty;
        ImmutableArray<HolidayRule>.Builder rules = ImmutableArray.CreateBuilder<HolidayRule>();
        foreach (ContentNode holiday in r.List(spec, "holidays"))
        {
            if (!r.Object(holiday, "holiday", ["name", "rule", "month"], ["day", "weekday", "nth", "observed"]))
            {
                continue;
            }

            string name = r.Str(holiday, "name") ?? string.Empty;
            string rule = r.Str(holiday, "rule") ?? string.Empty;
            int month = r.Int(holiday, "month") ?? 1;
            if (month is < 1 or > 12)
            {
                r.Schema(holiday, "month must be 1 to 12.");
                continue;
            }

            if (rule == "fixed")
            {
                int day = r.Int(holiday, "day") ?? 1;
                if (day < 1 || day > DateTime.DaysInMonth(2024, month))
                {
                    r.Schema(holiday, "day is outside the month.");
                    continue;
                }

                rules.Add(new HolidayRule(name, HolidayRuleKind.Fixed, month, day, DayOfWeek.Sunday, 0, r.Bool(holiday, "observed", required: false) ?? false));
            }
            else if (rule == "nthWeekday")
            {
                string weekday = r.Str(holiday, "weekday") ?? string.Empty;
                int nth = r.Int(holiday, "nth") ?? 1;
                if (!Enum.TryParse(weekday, ignoreCase: true, out DayOfWeek dayOfWeek) || nth is < -1 or 0 or > 5)
                {
                    r.Schema(holiday, "weekday must be a day name and nth 1 to 5 or -1 (last).");
                    continue;
                }

                rules.Add(new HolidayRule(name, HolidayRuleKind.NthWeekday, month, 0, dayOfWeek, nth, false));
            }
            else
            {
                r.Schema(holiday, "rule must be fixed or nthWeekday.");
            }
        }

        return new HolidayCalendar(id, region, rules.ToImmutable());
    }

    public static void SafetyCatalog(KindReader r, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["type"], ["allowedDomains", "deniedTools", "deniedBrands", "deniedCloudAccounts", "testCardNumbers"]))
        {
            return;
        }

        foreach (KeyValuePair<string, ContentNode> list in spec.Members.Where(m => m.Key != "type"))
        {
            foreach (ContentNode entry in r.List(spec, list.Key))
            {
                if (r.Object(entry, list.Key + " entry", ["value"], ["note"]) && string.IsNullOrWhiteSpace(r.Str(entry, "value")))
                {
                    r.Schema(entry, "A list entry needs a value.");
                }
            }
        }
    }

    public static OsBuildCatalog? OsBuilds(KindReader r, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["type", "horizon", "entries"], []))
        {
            return null;
        }

        string type = r.Str(spec, "type") ?? string.Empty;
        if (type != "osBuild")
        {
            r.Schema(spec.Get("type"), "Phase 1 supports catalogs of type osBuild.");
            return null;
        }

        DateOnly horizon = r.Date(spec, "horizon") ?? default;
        ImmutableArray<OsBuildEntry>.Builder entries = ImmutableArray.CreateBuilder<OsBuildEntry>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (ContentNode entry in r.List(spec, "entries"))
        {
            if (!r.Object(entry, "entry", ["id", "family", "product", "edition", "displayVersion", "build", "releasedOn"], ["servicingEnds", "sources"]))
            {
                continue;
            }

            string entryId = r.Str(entry, "id") ?? string.Empty;
            if (!seen.Add(entryId))
            {
                r.Error(ContentDiagnosticCodes.DuplicateId, entry, "Duplicate catalog entry id: " + entryId);
                continue;
            }

            DateOnly? released = r.Date(entry, "releasedOn");
            DateOnly? ends = r.Date(entry, "servicingEnds", required: false);
            ImmutableArray<string> sources = r.StringList(entry, "sources", required: false);
            if (sources.IsEmpty)
            {
                r.Error(ContentDiagnosticCodes.SchemaViolation, entry, "CT-5: catalog entries must list sources.");
            }

            if (released is { } rel && ends is { } end && end < rel)
            {
                r.Schema(entry, "servicingEnds is before releasedOn.");
            }

            if (released is { } rel2 && horizon != default && rel2 > horizon)
            {
                r.Schema(entry, "releasedOn is after the catalog horizon.");
            }

            entries.Add(new OsBuildEntry(
                entryId,
                r.Str(entry, "family") ?? string.Empty,
                r.Str(entry, "product") ?? string.Empty,
                r.StringList(entry, "edition"),
                r.Str(entry, "displayVersion") ?? string.Empty,
                r.Int(entry, "build") ?? 0,
                released ?? default,
                ends));
        }

        return new OsBuildCatalog(id, type, horizon, entries.ToImmutable());
    }

    public static AttackCatalog? Attack(KindReader r, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["version", "techniques"], ["attribution"]))
        {
            return null;
        }

        string version = r.Str(spec, "version") ?? string.Empty;
        ImmutableArray<AttackTechnique>.Builder techniques = ImmutableArray.CreateBuilder<AttackTechnique>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (ContentNode technique in r.List(spec, "techniques"))
        {
            if (!r.Object(technique, "technique", ["id", "name", "tactics"], ["revoked", "deprecated"]))
            {
                continue;
            }

            string id = r.Str(technique, "id") ?? string.Empty;
            if (!AttackIdPattern(id))
            {
                r.Schema(technique, "Technique ids look like T1110 or T1110.003.");
                continue;
            }

            if (!seen.Add(id))
            {
                r.Error(ContentDiagnosticCodes.DuplicateId, technique, "Duplicate technique: " + id);
                continue;
            }

            techniques.Add(new AttackTechnique(id, r.Str(technique, "name") ?? string.Empty, r.StringList(technique, "tactics"), r.Bool(technique, "revoked", required: false) ?? false, r.Bool(technique, "deprecated", required: false) ?? false));
        }

        return new AttackCatalog(version, techniques.ToImmutable());
    }

    public static ActivityProfile? Activity(KindReader r, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["activity"], ["grammars", "distributions", "text"]))
        {
            return null;
        }

        ImmutableDictionary<string, Distribution>.Builder distributions = ImmutableDictionary.CreateBuilder<string, Distribution>(StringComparer.Ordinal);
        if (spec.Get("distributions") is { Kind: NodeKind.Mapping } block)
        {
            foreach (KeyValuePair<string, ContentNode> member in block.Members)
            {
                if (r.DistOf(member.Value, member.Key) is { } dist)
                {
                    distributions[member.Key] = dist;
                }
            }
        }

        ImmutableDictionary<string, string>.Builder text = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (string section in new[] { "grammars", "text" })
        {
            if (spec.Get(section) is { Kind: NodeKind.Mapping } map)
            {
                foreach (KeyValuePair<string, ContentNode> member in map.Members)
                {
                    text[(section == "grammars" ? "grammar:" : string.Empty) + member.Key] = member.Value.Kind == NodeKind.Text ? member.Value.StringValue : string.Empty;
                }
            }
        }

        return new ActivityProfile(id, r.Str(spec, "activity") ?? string.Empty, distributions.ToImmutable(), text.ToImmutable());
    }

    public static Grammar? GrammarKind(KindReader r, string id, ContentNode spec)
    {
        if (!r.Object(spec, "spec", ["start", "rules"], []))
        {
            return null;
        }

        string start = r.Str(spec, "start") ?? string.Empty;
        ImmutableDictionary<string, ImmutableArray<GrammarAlternative>>.Builder rules = ImmutableDictionary.CreateBuilder<string, ImmutableArray<GrammarAlternative>>(StringComparer.Ordinal);
        if (spec.Get("rules") is not { Kind: NodeKind.Mapping } block)
        {
            r.Schema(spec.Get("rules"), "rules must be a mapping of rule name to alternatives.");
            return null;
        }

        foreach (KeyValuePair<string, ContentNode> rule in block.Members)
        {
            ImmutableArray<GrammarAlternative>.Builder alternatives = ImmutableArray.CreateBuilder<GrammarAlternative>();
            if (rule.Value.Kind != NodeKind.Array || rule.Value.Items.IsEmpty)
            {
                r.Schema(rule.Value, $"Rule '{rule.Key}' needs a non-empty list of alternatives.");
                continue;
            }

            foreach (ContentNode alt in rule.Value.Items)
            {
                if (r.Object(alt, "alternative", ["text", "weight"], []))
                {
                    double weight = r.Double(alt, "weight") ?? 1;
                    if (weight <= 0 || double.IsNaN(weight) || double.IsInfinity(weight))
                    {
                        r.Error(ContentDiagnosticCodes.DatasetWeightsInvalid, alt, "Grammar weights must be positive and finite.");
                        continue;
                    }

                    alternatives.Add(new GrammarAlternative(r.Str(alt, "text") ?? string.Empty, weight));
                }
            }

            rules[rule.Key] = alternatives.ToImmutable();
        }

        ImmutableDictionary<string, ImmutableArray<GrammarAlternative>> built = rules.ToImmutable();
        if (!built.ContainsKey(start))
        {
            r.Error(ContentDiagnosticCodes.ReferenceNotFound, spec, $"The start rule '{start}' is not defined.");
            return null;
        }

        foreach (KeyValuePair<string, ImmutableArray<GrammarAlternative>> rule in built)
        {
            foreach (GrammarAlternative alt in rule.Value)
            {
                int i = 0;
                while ((i = alt.Text.IndexOf('<', i)) >= 0)
                {
                    int close = alt.Text.IndexOf('>', i);
                    if (close < 0)
                    {
                        break;
                    }

                    string reference = alt.Text[(i + 1)..close];
                    if (!built.ContainsKey(reference))
                    {
                        r.Error(ContentDiagnosticCodes.ReferenceNotFound, spec, $"Rule '{rule.Key}' refers to the unknown rule '{reference}'.");
                    }

                    i = close + 1;
                }
            }
        }

        return new Grammar(id, start, built);
    }

    public static TemplateSet? Templates(KindReader r, string id, ContentNode spec, Func<string, string?> readTemplate)
    {
        if (!r.Object(spec, "spec", ["outputFormat", "slots", "templates"], ["minimumDistinct3GramRatio"]))
        {
            return null;
        }

        ImmutableArray<TemplateEntry>.Builder entries = ImmutableArray.CreateBuilder<TemplateEntry>();
        foreach (ContentNode entry in r.List(spec, "templates"))
        {
            if (!r.Object(entry, "template", ["id", "file", "weight"], []))
            {
                continue;
            }

            string file = r.Str(entry, "file") ?? string.Empty;
            string? text = readTemplate(file);
            if (text is null)
            {
                r.Error(ContentDiagnosticCodes.ReferenceNotFound, entry, "Template file not found: " + file);
                continue;
            }

            IReadOnlyList<string> paths = Mustache.Paths(text, out string? error);
            if (error is not null)
            {
                r.Error(ContentDiagnosticCodes.TemplateInvalid, entry, $"{file}: {error}");
                continue;
            }

            ImmutableArray<string> slots = r.StringList(spec, "slots");
            foreach (string path in paths)
            {
                string root = path == "." ? "." : path.Split('.')[0];
                if (root != "." && Array.IndexOf([.. slots], root) < 0)
                {
                    r.Error(ContentDiagnosticCodes.TemplateUnknownPath, entry, $"{file} refers to '{path}', which is not a declared slot (VY1270).");
                }
            }

            entries.Add(new TemplateEntry(r.Str(entry, "id") ?? string.Empty, text, r.Double(entry, "weight") ?? 1));
        }

        return new TemplateSet(id, r.Str(spec, "outputFormat") ?? string.Empty, r.StringList(spec, "slots"), entries.ToImmutable());
    }

    private static bool AttackIdPattern(string id)
    {
        if (id.Length is not (5 or 9) || id[0] != 'T')
        {
            return false;
        }

        for (int i = 1; i < 5; i++)
        {
            if (!char.IsAsciiDigit(id[i]))
            {
                return false;
            }
        }

        if (id.Length == 9)
        {
            if (id[5] != '.')
            {
                return false;
            }

            for (int i = 6; i < 9; i++)
            {
                if (!char.IsAsciiDigit(id[i]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
