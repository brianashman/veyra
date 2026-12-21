using System.Collections.Generic;

namespace Veyra.Content.Safety;

/// <summary>Explanations of diagnostic codes for <c>veyra content explain</c>.</summary>
public static class DiagnosticExplanations
{
    private static readonly Dictionary<string, string> _explanations = new(System.StringComparer.Ordinal)
    {
        ["VY1001"] = "A content file is not valid UTF-8. Save it as UTF-8 without a byte order mark.",
        ["VY1002"] = "A content file starts with a UTF-8 byte order mark. Remove it.",
        ["VY1003"] = "A path inside a pack uses characters that are not allowed. Use lower-case ASCII letters, digits, '-', '.' and '/', plus the LICENSES folder.",
        ["VY1004"] = "A path inside a pack leaves the pack (for example '..'). Paths must stay inside the pack folder.",
        ["VY1005"] = "A path inside a pack is absolute. Use paths relative to the pack root.",
        ["VY1006"] = "A path uses a reserved Windows device name such as CON or NUL.",
        ["VY1007"] = "A .veyrapack archive is not a valid ZIP file.",
        ["VY1008"] = "An archive has more entries than the limit (20,000).",
        ["VY1009"] = "An archive expands beyond the size limit (512 MiB).",
        ["VY1010"] = "An archive entry compresses more than 100:1, which looks like a compression bomb.",
        ["VY1011"] = "An archive contains a symbolic link. Links are never followed or extracted.",
        ["VY1012"] = "An archive contains the same path twice.",
        ["VY1013"] = "A file is larger than its limit (YAML 4 MiB, datasets 64 MiB).",
        ["VY1020"] = "The YAML cannot be parsed. The message gives the line and column.",
        ["VY1021"] = "A file contains more than one YAML document.",
        ["VY1022"] = "A YAML file is empty.",
        ["VY1023"] = "YAML anchors are not allowed in content (restricted profile).",
        ["VY1024"] = "YAML aliases are not allowed in content (restricted profile).",
        ["VY1025"] = "YAML merge keys are not allowed in content (restricted profile).",
        ["VY1026"] = "Explicit YAML tags are not allowed in content (restricted profile).",
        ["VY1027"] = "A mapping has the same key twice.",
        ["VY1028"] = "A mapping key is not a plain scalar.",
        ["VY1029"] = "The YAML nests deeper than 64 levels.",
        ["VY1030"] = "The YAML has more nodes than the limit (1,000,000).",
        ["VY1031"] = "A scalar is longer than 1 MiB.",
        ["VY1032"] = "The YAML parser met an unexpected event.",
        ["VY1100"] = "A document does not match its schema: a required field is missing, an unknown field is present, or a value has the wrong type. Run `veyra content schema export` for the schemas.",
        ["VY1101"] = "The document's kind or apiVersion is unknown. Phase 1 supports apiVersion veyra/v1 and the kinds listed by `veyra content schema export`.",
        ["VY1102"] = "A reference does not resolve: a file, a content id, a binding, a dataset or a catalog entry does not exist.",
        ["VY1103"] = "Two items of the same kind have the same identifier.",
        ["VY1104"] = "A template is malformed: an unterminated tag, unbalanced sections, or a tag type that is not allowed (partials, raw output).",
        ["VY1201"] = "A scenario step uses an activity that does not exist. Activities are code; scenarios only select and parameterize them.",
        ["VY1202"] = "A step passes a parameter the activity does not have, or omits one it needs.",
        ["VY1210"] = "A reference points at an unknown binding, step or parameter.",
        ["VY1211"] = "A selector tests an attribute that hosts or accounts do not have.",
        ["VY1220"] = "A technique id is not in the pinned ATT&CK release.",
        ["VY1221"] = "A technique is revoked or deprecated in the pinned ATT&CK release.",
        ["VY1230"] = "The timeline has a cycle, or a goto points at an unknown step.",
        ["VY1240"] = "An expectation names a source that no action of the step's activity can produce.",
        ["VY1250"] = "A question refers to an answer the answer key does not have, or an answer is never asked.",
        ["VY1260"] = "The scenario declares no benign twin and no family exemption.",
        ["VY1270"] = "A template refers to an unknown path, or learner-visible text uses a ground-truth path.",
        ["VY1400"] = "The pack manifest is invalid: the id must match ^[a-z0-9]+(\\.[a-z0-9-]+)+$ and the version must be a semantic version.",
        ["VY1405"] = "A text file contains a carriage return. Content files use LF line endings so that pack digests are identical on every system.",
        ["VY1420"] = "A dataset lacks required provenance (source, license, retrieved, transformation).",
        ["VY1421"] = "A dataset file does not match its declared columns.",
        ["VY1422"] = "Dataset weights are not finite and non-negative, or are all zero.",
        ["VY1430"] = "A banned placeholder word or phrase appears in content (for example lorem ipsum, John Doe, foo, bar, Acme).",
        ["VY1501"] = "A public IPv4 or IPv6 address appears. Use RFC 1918, 192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24, 198.18.0.0/15, fd00::/8, 2001:db8::/32 or 3fff::/20.",
        ["VY1502"] = "A domain name is outside the reserved namespaces (.example, .internal, .test, .invalid) and the platform-intrinsic allow list.",
        ["VY1503"] = "An email address uses a domain outside the reserved namespaces.",
        ["VY1504"] = "A telephone number is outside the fictional ranges (+1 NXX-555-0100 to 0199; Ofcom drama ranges).",
        ["VY1505"] = "Executable magic bytes (PE, ELF, Mach-O) appear, or an encoded blob decodes to them. Veyra never carries executable content.",
        ["VY1506"] = "A secret-shaped string appears (a provider-prefixed key or a high-entropy token).",
        ["VY1507"] = "A PEM private key block appears. Veyra never carries key material.",
        ["VY1508"] = "A real malware family, offensive tool or threat-actor name appears. Adversary tools are fictional.",
        ["VY1509"] = "A real brand appears in a template that could impersonate it.",
        ["VY1510"] = "A URL points outside the reserved namespaces and the allow list.",
        ["VY1511"] = "A cryptocurrency wallet address pattern appears.",
        ["VY1512"] = "An onion service address appears.",
        ["VY1513"] = "A working offensive script construct appears (download and execute, reflective loading, memory injection, security-tool tampering, credential access).",
        ["VY1514"] = "A macro-enabled or active-content document format appears.",
        ["VY1515"] = "A publicly known cloud account id appears.",
        ["VY1516"] = "A government identifier in an issued range appears (US SSN areas 000, 666 and 900 to 999 are never issued).",
        ["VY1517"] = "A payment card number that is not a documented test number appears.",
        ["VY2101"] = "The run window ends more than 90 days after the curated horizon of an OS catalog. Use an earlier window or --allow-projected-versions.",
        ["VY3101"] = "The scenario is not compatible with the chosen blueprint.",
        ["VY3102"] = "A scenario parameter is unknown, not a number, or outside its range.",
        ["VY3103"] = "A binding matched nothing in the generated world and has no fallback.",
        ["VY3104"] = "The sensor posture cannot observe an expectation the scenario marks as required.",
        ["VY3105"] = "The scenario does not fit the window. Use a longer window.",
        ["VY3106"] = "A step meant to run inside another step's session runs outside it.",
        ["VY3107"] = "No time inside the requested local window was found.",
    };

    /// <summary>Gets all explained codes.</summary>
    public static IReadOnlyCollection<string> Codes => _explanations.Keys;

    /// <summary>Looks up the explanation of a code.</summary>
    /// <param name="code">The code, for example <c>VY1220</c>.</param>
    /// <returns>The explanation, or null when the code is unknown.</returns>
    public static string? Explain(string code) => _explanations.GetValueOrDefault(code?.Trim().ToUpperInvariant() ?? string.Empty);
}
