using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Text;
using Veyra.Content.Reading;
using Veyra.Core.Validation;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Veyra.Content.Yaml;

/// <summary>
/// Parses YAML files under Veyra's restricted authoring profile (ADR-0011) using only
/// <see cref="Parser"/> (event stream). Never uses YamlDotNet's reflection serializer or
/// deserializer (A-8).
/// </summary>
public static class RestrictedYamlParser
{
    private const int MaxReportedDiagnostics = 100;
    private const string MergeTagLong = "tag:yaml.org,2002:merge";
    private const string MergeTagShort = "!!merge";

    /// <summary>
    /// Reads and parses a UTF-8 YAML stream under the restricted profile and configured limits.
    /// </summary>
    /// <param name="stream">The readable input stream.</param>
    /// <param name="file">Optional relative file path for diagnostic locations.</param>
    /// <param name="packId">Optional pack identifier for diagnostic locations.</param>
    /// <param name="limits">Optional limits (defaults to <see cref="ContentLimits.Default"/>).</param>
    /// <returns>The parse result with root node and located diagnostics.</returns>
    public static YamlParseResult ParseStream(
        Stream stream,
        string? file = null,
        string? packId = null,
        ContentLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        ContentLimits effectiveLimits = limits ?? ContentLimits.Default;
        effectiveLimits.ValidatePositive();

        DiagnosticLocation baseLocation = new(Pack: packId, File: file);
        List<Diagnostic> diagnostics = [];

        if (!ContentTextValidator.TryReadBoundedBytes(
            stream,
            effectiveLimits.MaxYamlFileBytes,
            baseLocation,
            out byte[] rawBytes,
            diagnostics))
        {
            return new YamlParseResult(null, diagnostics, 0, 0);
        }

        return Parse(rawBytes.AsSpan(), file, packId, effectiveLimits);
    }

    /// <summary>
    /// Parses raw UTF-8 YAML bytes under the restricted profile, rejecting BOM, invalid UTF-8,
    /// CR bytes (VY1405), size violations, anchors, aliases, merge keys, explicit tags,
    /// duplicate mapping keys, multiple documents, and depth/node/scalar limits.
    /// </summary>
    /// <param name="utf8Bytes">The raw file bytes.</param>
    /// <param name="file">Optional relative file path for diagnostic locations.</param>
    /// <param name="packId">Optional pack identifier for diagnostic locations.</param>
    /// <param name="limits">Optional limits (defaults to <see cref="ContentLimits.Default"/>).</param>
    /// <returns>The parse result with root node and located diagnostics.</returns>
    public static YamlParseResult Parse(
        ReadOnlySpan<byte> utf8Bytes,
        string? file = null,
        string? packId = null,
        ContentLimits? limits = null)
    {
        ContentLimits effectiveLimits = limits ?? ContentLimits.Default;
        effectiveLimits.ValidatePositive();

        DiagnosticLocation baseLocation = new(Pack: packId, File: file);
        List<Diagnostic> diagnostics = [];

        if (utf8Bytes.Length > effectiveLimits.MaxYamlFileBytes)
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.FileSizeLimitExceeded,
                DiagnosticSeverity.Error,
                $"YAML file exceeds the maximum allowed size of {effectiveLimits.MaxYamlFileBytes} bytes.",
                baseLocation,
                "Reduce the YAML file size or split content across smaller files."));
            return new YamlParseResult(null, diagnostics, 0, 0);
        }

        ContentTextValidator.TryDecodeStrictUtf8Lf(utf8Bytes, baseLocation, diagnostics, out string? text);
        if (text is null)
        {
            return new YamlParseResult(null, diagnostics, 0, 0);
        }

        return ParseValidatedText(text, baseLocation, effectiveLimits, diagnostics);
    }

    /// <summary>
    /// Parses an in-memory YAML string under the restricted profile. Also checks UTF-8 byte size,
    /// leading BOM character, and CR characters.
    /// </summary>
    /// <param name="yamlText">The YAML text to parse.</param>
    /// <param name="file">Optional relative file path for diagnostic locations.</param>
    /// <param name="packId">Optional pack identifier for diagnostic locations.</param>
    /// <param name="limits">Optional limits (defaults to <see cref="ContentLimits.Default"/>).</param>
    /// <returns>The parse result with root node and located diagnostics.</returns>
    public static YamlParseResult ParseText(
        string yamlText,
        string? file = null,
        string? packId = null,
        ContentLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(yamlText);

        ContentLimits effectiveLimits = limits ?? ContentLimits.Default;
        effectiveLimits.ValidatePositive();

        DiagnosticLocation baseLocation = new(Pack: packId, File: file);
        List<Diagnostic> diagnostics = [];

        int byteCount = Encoding.UTF8.GetByteCount(yamlText);
        if (byteCount > effectiveLimits.MaxYamlFileBytes)
        {
            diagnostics.Add(new Diagnostic(
                ContentDiagnosticCodes.FileSizeLimitExceeded,
                DiagnosticSeverity.Error,
                $"YAML file exceeds the maximum allowed size of {effectiveLimits.MaxYamlFileBytes} bytes.",
                baseLocation,
                "Reduce the YAML file size or split content across smaller files."));
            return new YamlParseResult(null, diagnostics, 0, 0);
        }

        string textToParse = yamlText;
        if (textToParse.Length > 0 && textToParse[0] == '\uFEFF')
        {
            AddDiagnostic(
                diagnostics,
                ContentDiagnosticCodes.EncodingBomForbidden,
                "UTF-8 byte order mark (BOM) is forbidden in content files.",
                baseLocation with { Line = 1, Column = 1 },
                "Save the file as UTF-8 without BOM.");
            textToParse = textToParse[1..];
        }

        int line = 1;
        int column = 1;
        for (int i = 0; i < textToParse.Length; i++)
        {
            char ch = textToParse[i];
            if (ch == '\r')
            {
                AddDiagnostic(
                    diagnostics,
                    ContentDiagnosticCodes.LineEndingCrForbidden,
                    "Carriage return byte (CR, 0x0D) is forbidden; content files must use LF line endings.",
                    baseLocation with { Line = line, Column = column },
                    "Convert line endings from CRLF/CR to LF.");
                column++;
            }
            else if (ch == '\n')
            {
                line++;
                column = 1;
            }
            else
            {
                column++;
            }
        }

        return ParseValidatedText(textToParse, baseLocation, effectiveLimits, diagnostics);
    }

    private static YamlParseResult ParseValidatedText(
        string text,
        DiagnosticLocation baseLocation,
        ContentLimits limits,
        List<Diagnostic> diagnostics)
    {
        int nodeCount = 0;
        int maxDepthObserved = 0;
        int documentCount = 0;
        YamlValue? root = null;
        Stack<ContainerFrame> stack = new();

        try
        {
            using StringReader reader = new(text);
            Parser parser = new(reader);

            while (parser.MoveNext())
            {
                ParsingEvent? current = parser.Current;
                if (current is null)
                {
                    continue;
                }

                YamlPosition position = ToPosition(current.Start);
                DiagnosticLocation location = baseLocation with { Line = position.Line, Column = position.Column };

                switch (current)
                {
                    case StreamStart:
                    case StreamEnd:
                        break;

                    case DocumentStart docStart:
                        if (documentCount >= 1)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlMultipleDocuments,
                                "Multiple YAML documents in a single file are forbidden.",
                                location,
                                "Split additional documents into separate files.");
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        documentCount++;
                        if (HasCustomTagDirective(docStart.Tags))
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlExplicitTagForbidden,
                                "Explicit %TAG directives are forbidden in the restricted YAML profile.",
                                location,
                                "Remove %TAG directives; all values are typed by the content schema.");
                        }

                        break;

                    case DocumentEnd:
                        break;

                    case MappingStart mappingStart:
                        if (!TryIncrementNodeCount(ref nodeCount, limits.MaxYamlNodes, location, diagnostics))
                        {
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        CheckForbiddenAnchor(mappingStart.Anchor, location, diagnostics);
                        CheckForbiddenTag(mappingStart.Tag, location, diagnostics);

                        if (stack.Count > 0 && stack.Peek() is MappingFrame { ExpectingKey: true })
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlNonScalarKey,
                                "Mapping keys must be scalars; mapping keys are forbidden.",
                                location,
                                "Use a plain or quoted scalar key.");
                        }

                        int mappingDepth = stack.Count + 1;
                        if (mappingDepth > maxDepthObserved)
                        {
                            maxDepthObserved = mappingDepth;
                        }

                        if (mappingDepth > limits.MaxYamlDepth)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlDepthLimitExceeded,
                                $"YAML nesting depth {mappingDepth} exceeds the maximum allowed depth of {limits.MaxYamlDepth}.",
                                location,
                                "Flatten the YAML structure to stay within the nesting limit.");
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        stack.Push(MappingFrame.Create(position));
                        break;

                    case MappingEnd:
                        if (stack.Count == 0 || stack.Pop() is not MappingFrame completedMapping)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlUnexpectedEvent,
                                "Unexpected mapping end event in YAML stream.",
                                location,
                                "Check YAML indentation and braces.");
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        var mappingValue = completedMapping.ToYamlMapping();
                        AttachValue(mappingValue, stack, ref root, location, diagnostics);
                        break;

                    case SequenceStart sequenceStart:
                        if (!TryIncrementNodeCount(ref nodeCount, limits.MaxYamlNodes, location, diagnostics))
                        {
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        CheckForbiddenAnchor(sequenceStart.Anchor, location, diagnostics);
                        CheckForbiddenTag(sequenceStart.Tag, location, diagnostics);

                        if (stack.Count > 0 && stack.Peek() is MappingFrame { ExpectingKey: true })
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlNonScalarKey,
                                "Mapping keys must be scalars; sequence keys are forbidden.",
                                location,
                                "Use a plain or quoted scalar key.");
                        }

                        int sequenceDepth = stack.Count + 1;
                        if (sequenceDepth > maxDepthObserved)
                        {
                            maxDepthObserved = sequenceDepth;
                        }

                        if (sequenceDepth > limits.MaxYamlDepth)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlDepthLimitExceeded,
                                $"YAML nesting depth {sequenceDepth} exceeds the maximum allowed depth of {limits.MaxYamlDepth}.",
                                location,
                                "Flatten the YAML structure to stay within the nesting limit.");
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        stack.Push(SequenceFrame.Create(position));
                        break;

                    case SequenceEnd:
                        if (stack.Count == 0 || stack.Pop() is not SequenceFrame completedSequence)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlUnexpectedEvent,
                                "Unexpected sequence end event in YAML stream.",
                                location,
                                "Check YAML indentation and brackets.");
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        var sequenceValue = completedSequence.ToYamlSequence();
                        AttachValue(sequenceValue, stack, ref root, location, diagnostics);
                        break;

                    case Scalar scalar:
                        if (!TryIncrementNodeCount(ref nodeCount, limits.MaxYamlNodes, location, diagnostics))
                        {
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        int scalarByteLength = Encoding.UTF8.GetByteCount(scalar.Value);
                        if (scalarByteLength > limits.MaxScalarLengthBytes)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlScalarLengthExceeded,
                                $"YAML scalar length of {scalarByteLength} bytes exceeds the maximum allowed length of {limits.MaxScalarLengthBytes} bytes.",
                                location,
                                "Shorten the scalar or move large data to a dataset file.");
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        CheckForbiddenAnchor(scalar.Anchor, location, diagnostics);

                        bool isMappingKey = stack.Count > 0 && stack.Peek() is MappingFrame { ExpectingKey: true };
                        bool isMergeTag = IsMergeTag(scalar.Tag);
                        bool isPlainMergeKey = isMappingKey &&
                                               scalar.Style == ScalarStyle.Plain &&
                                               string.Equals(scalar.Value, "<<", StringComparison.Ordinal);

                        if (isMergeTag || isPlainMergeKey)
                        {
                            AddDiagnostic(
                                diagnostics,
                                ContentDiagnosticCodes.YamlMergeKeyForbidden,
                                "YAML merge keys ('<<' / '!!merge') are forbidden in the restricted profile.",
                                location,
                                "Explicitly list all keys or reuse content via pack references.");
                        }
                        else
                        {
                            CheckForbiddenTag(scalar.Tag, location, diagnostics);
                        }

                        bool isQuoted = scalar.Style is ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted;
                        YamlScalar scalarNode = new(scalar.Value, position, isQuoted);
                        AttachValue(scalarNode, stack, ref root, location, diagnostics);
                        break;

                    case AnchorAlias alias:
                        if (!TryIncrementNodeCount(ref nodeCount, limits.MaxYamlNodes, location, diagnostics))
                        {
                            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
                        }

                        AddDiagnostic(
                            diagnostics,
                            ContentDiagnosticCodes.YamlAliasForbidden,
                            $"YAML alias '*{alias.Value}' is forbidden in the restricted profile.",
                            location,
                            "Remove aliases and use explicit content references instead.");

                        YamlScalar aliasPlaceholder = new(alias.Value.Value, position, IsQuoted: false);
                        AttachValue(aliasPlaceholder, stack, ref root, location, diagnostics);
                        break;

                    default:
                        AddDiagnostic(
                            diagnostics,
                            ContentDiagnosticCodes.YamlUnexpectedEvent,
                            $"Unexpected YAML parser event '{current.GetType().Name}'.",
                            location,
                            "Use only standard YAML mappings, sequences, and scalars.");
                        break;
                }
            }
        }
        catch (YamlException ex)
        {
            YamlPosition position = ToPosition(ex.Start);
            AddDiagnostic(
                diagnostics,
                ContentDiagnosticCodes.YamlSyntaxError,
                $"YAML syntax error: {ex.Message}",
                baseLocation with { Line = position.Line, Column = position.Column },
                "Fix the YAML syntax at the reported line and column.");
            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
        }
        catch (InvalidOperationException ex)
        {
            // YamlDotNet 18.1.2 Scanner.ScanPlainScalar can throw InvalidOperationException
            // on malformed flow-collection / plain-scalar combinations discovered by fuzzing.
            AddDiagnostic(
                diagnostics,
                ContentDiagnosticCodes.YamlSyntaxError,
                $"YAML parser error: {ex.Message}",
                baseLocation with { Line = 1, Column = 1 },
                "Fix the malformed YAML input.");
            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
        }

        if (documentCount == 0 || root is null)
        {
            AddDiagnostic(
                diagnostics,
                ContentDiagnosticCodes.YamlEmptyDocument,
                "YAML file does not contain a document root value.",
                baseLocation with { Line = 1, Column = 1 },
                "Provide a single YAML document.");
            return new YamlParseResult(null, diagnostics, nodeCount, maxDepthObserved);
        }

        bool hasErrors = false;
        for (int i = 0; i < diagnostics.Count; i++)
        {
            if (diagnostics[i].Severity == DiagnosticSeverity.Error)
            {
                hasErrors = true;
                break;
            }
        }

        return new YamlParseResult(hasErrors ? null : root, diagnostics, nodeCount, maxDepthObserved);
    }

    private static void AttachValue(
        YamlValue value,
        Stack<ContainerFrame> stack,
        ref YamlValue? root,
        DiagnosticLocation location,
        List<Diagnostic> diagnostics)
    {
        if (stack.Count == 0)
        {
            root = value;
            return;
        }

        ContainerFrame parent = stack.Peek();
        if (parent is SequenceFrame sequence)
        {
            sequence.Items.Add(value);
            return;
        }

        if (parent is MappingFrame mapping)
        {
            if (mapping.ExpectingKey)
            {
                if (value is YamlScalar keyScalar)
                {
                    if (!mapping.SeenKeys.Add(keyScalar.Value))
                    {
                        AddDiagnostic(
                            diagnostics,
                            ContentDiagnosticCodes.YamlDuplicateKey,
                            $"Duplicate mapping key '{keyScalar.Value}'.",
                            location,
                            "Remove or rename the duplicate key.");
                    }

                    mapping.PendingKey = keyScalar;
                }
                else
                {
                    mapping.PendingKey = new YamlScalar(string.Empty, value.Position, IsQuoted: false);
                }

                mapping.ExpectingKey = false;
            }
            else
            {
                YamlScalar key = mapping.PendingKey ?? new YamlScalar(string.Empty, value.Position, IsQuoted: false);
                mapping.Entries.Add(new YamlMappingEntry(key, value));
                mapping.PendingKey = null;
                mapping.ExpectingKey = true;
            }
        }
    }

    private static bool TryIncrementNodeCount(
        ref int nodeCount,
        int maxNodes,
        DiagnosticLocation location,
        List<Diagnostic> diagnostics)
    {
        nodeCount++;
        if (nodeCount > maxNodes)
        {
            AddDiagnostic(
                diagnostics,
                ContentDiagnosticCodes.YamlNodeLimitExceeded,
                $"YAML node count exceeds the maximum allowed limit of {maxNodes} nodes.",
                location,
                "Reduce the number of nodes or split content across smaller files.");
            return false;
        }

        return true;
    }

    private static void CheckForbiddenAnchor(
        AnchorName anchor,
        DiagnosticLocation location,
        List<Diagnostic> diagnostics)
    {
        if (!anchor.IsEmpty)
        {
            AddDiagnostic(
                diagnostics,
                ContentDiagnosticCodes.YamlAnchorForbidden,
                $"YAML anchor '&{anchor.Value}' is forbidden in the restricted profile.",
                location,
                "Remove anchors and use explicit content references instead.");
        }
    }

    private static void CheckForbiddenTag(
        TagName tag,
        DiagnosticLocation location,
        List<Diagnostic> diagnostics)
    {
        if (tag.IsEmpty)
        {
            return;
        }

        AddDiagnostic(
            diagnostics,
            ContentDiagnosticCodes.YamlExplicitTagForbidden,
            $"Explicit YAML tag '{tag.Value}' is forbidden in the restricted profile.",
            location,
            "Remove explicit tags; types are determined by the content schema.");
    }

    private static bool HasCustomTagDirective(TagDirectiveCollection? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return false;
        }

        foreach (YamlDotNet.Core.Tokens.TagDirective directive in tags)
        {
            bool isDefaultPrimary = string.Equals(directive.Handle, "!", StringComparison.Ordinal) &&
                                    string.Equals(directive.Prefix, "!", StringComparison.Ordinal);
            bool isDefaultSecondary = string.Equals(directive.Handle, "!!", StringComparison.Ordinal) &&
                                      string.Equals(directive.Prefix, "tag:yaml.org,2002:", StringComparison.Ordinal);
            if (!isDefaultPrimary && !isDefaultSecondary)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMergeTag(TagName tag)
    {
        return !tag.IsEmpty &&
               (string.Equals(tag.Value, MergeTagLong, StringComparison.Ordinal) ||
                string.Equals(tag.Value, MergeTagShort, StringComparison.Ordinal));
    }

    private static void AddDiagnostic(
        List<Diagnostic> diagnostics,
        string code,
        string message,
        DiagnosticLocation location,
        string hint)
    {
        if (diagnostics.Count < MaxReportedDiagnostics)
        {
            diagnostics.Add(new Diagnostic(code, DiagnosticSeverity.Error, message, location, hint));
        }
    }

    private static YamlPosition ToPosition(Mark mark)
    {
        int line = mark.Line <= 0 ? 1 : (int)Math.Min(mark.Line, int.MaxValue);
        int column = mark.Column <= 0 ? 1 : (int)Math.Min(mark.Column, int.MaxValue);
        return new YamlPosition(line, column);
    }

    private abstract class ContainerFrame
    {
    }

    private sealed class SequenceFrame : ContainerFrame
    {
        private SequenceFrame(YamlPosition position)
        {
            Position = position;
        }

        public YamlPosition Position { get; }

        public List<YamlValue> Items { get; } = [];

        public static SequenceFrame Create(YamlPosition position) => new(position);

        public YamlSequence ToYamlSequence() => new(Items.ToImmutableArray(), Position);
    }

    private sealed class MappingFrame : ContainerFrame
    {
        private MappingFrame(YamlPosition position)
        {
            Position = position;
        }

        public YamlPosition Position { get; }

        public List<YamlMappingEntry> Entries { get; } = [];

        public HashSet<string> SeenKeys { get; } = new(StringComparer.Ordinal);

        public bool ExpectingKey { get; set; } = true;

        public YamlScalar? PendingKey { get; set; }

        public static MappingFrame Create(YamlPosition position) => new(position);

        public YamlMapping ToYamlMapping() => new(Entries.ToImmutableArray(), Position);
    }
}
