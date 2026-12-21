using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Veyra.Core.Text;

/// <summary>
/// A logic-less subset of Mustache (content packs spec §9): variables, sections over lists, inverted sections and comments.
/// No partials, lambdas, file access or escaping. Contexts are string-keyed dictionaries, lists, strings, numbers and booleans.
/// </summary>
internal static partial class Mustache
{
    // Tags that stand alone on a line (sections, inverted sections, comments) take their line with them, as in the Mustache specification.
    [GeneratedRegex(@"(?m)^[ \t]*(\{\{[#^/!][^}]*\}\})[ \t]*\n")]
    private static partial Regex StandaloneTagLine();

    private enum TokenKind
    {
        Text,
        Variable,
        SectionStart,
        InvertedStart,
        SectionEnd,
    }

    private readonly record struct Token(TokenKind Kind, string Value, int Position);

    /// <summary>Renders a template. Unknown paths render as empty text.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, object?> context)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(context);
        template = StandaloneTagLine().Replace(template, "$1");
        List<Token> tokens = Tokenize(template, out string? error);
        if (error is not null)
        {
            throw new FormatException(error);
        }

        var output = new StringBuilder(template.Length + 64);
        int index = 0;
        RenderBlock(tokens, ref index, [context], output, endName: null);
        return output.ToString();
    }

    /// <summary>Lists every variable and section path a template refers to, and reports malformed templates.</summary>
    public static IReadOnlyList<string> Paths(string template, out string? error)
    {
        template = StandaloneTagLine().Replace(template, "$1");
        List<Token> tokens = Tokenize(template, out error);
        List<string> paths = [];
        Stack<string> open = new();
        foreach (Token t in tokens)
        {
            switch (t.Kind)
            {
                case TokenKind.Variable:
                    if (open.Count == 0)
                    {
                        paths.Add(t.Value);
                    }

                    break;
                case TokenKind.SectionStart:
                case TokenKind.InvertedStart:
                    if (open.Count == 0)
                    {
                        paths.Add(t.Value);
                    }

                    open.Push(t.Value);
                    break;
                case TokenKind.SectionEnd:
                    if (open.Count == 0 || open.Pop() != t.Value)
                    {
                        error ??= "Unbalanced section end: " + t.Value;
                    }

                    break;
            }
        }

        if (open.Count > 0)
        {
            error ??= "Unclosed section: " + open.Peek();
        }

        return paths;
    }

    private static List<Token> Tokenize(string template, out string? error)
    {
        error = null;
        List<Token> tokens = [];
        int i = 0;
        while (i < template.Length)
        {
            int open = template.IndexOf("{{", i, StringComparison.Ordinal);
            if (open < 0)
            {
                tokens.Add(new Token(TokenKind.Text, template[i..], i));
                break;
            }

            if (open > i)
            {
                tokens.Add(new Token(TokenKind.Text, template[i..open], i));
            }

            int close = template.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                error = "Unterminated tag at position " + open.ToString(CultureInfo.InvariantCulture);
                return tokens;
            }

            string inner = template[(open + 2)..close].Trim();
            i = close + 2;
            if (inner.Length == 0)
            {
                error = "Empty tag at position " + open.ToString(CultureInfo.InvariantCulture);
                return tokens;
            }

            switch (inner[0])
            {
                case '!':
                    break;
                case '#':
                    tokens.Add(new Token(TokenKind.SectionStart, inner[1..].Trim(), open));
                    break;
                case '^':
                    tokens.Add(new Token(TokenKind.InvertedStart, inner[1..].Trim(), open));
                    break;
                case '/':
                    tokens.Add(new Token(TokenKind.SectionEnd, inner[1..].Trim(), open));
                    break;
                case '>':
                case '{':
                case '&':
                case '=':
                    error = "Unsupported tag '" + inner[0] + "' (partials, raw and delimiter tags are not allowed).";
                    return tokens;
                default:
                    tokens.Add(new Token(TokenKind.Variable, inner, open));
                    break;
            }
        }

        return tokens;
    }

    private static void RenderBlock(List<Token> tokens, ref int index, List<object?> stack, StringBuilder output, string? endName)
    {
        while (index < tokens.Count)
        {
            Token token = tokens[index];
            switch (token.Kind)
            {
                case TokenKind.Text:
                    output.Append(token.Value);
                    index++;
                    break;
                case TokenKind.Variable:
                    output.Append(Format(Resolve(stack, token.Value)));
                    index++;
                    break;
                case TokenKind.SectionStart:
                case TokenKind.InvertedStart:
                    {
                        object? value = Resolve(stack, token.Value);
                        bool truthy = IsTruthy(value);
                        int bodyStart = index + 1;
                        if (token.Kind == TokenKind.InvertedStart)
                        {
                            index = bodyStart;
                            if (!truthy)
                            {
                                RenderBlock(tokens, ref index, stack, output, token.Value);
                            }
                            else
                            {
                                SkipBlock(tokens, ref index, token.Value);
                            }

                            break;
                        }

                        if (!truthy)
                        {
                            index = bodyStart;
                            SkipBlock(tokens, ref index, token.Value);
                            break;
                        }

                        int after = bodyStart;
                        IEnumerable<object?> items = value is IEnumerable and not string and not IReadOnlyDictionary<string, object?> ? Enumerate((IEnumerable)value) : [value];
                        foreach (object? item in items)
                        {
                            int cursor = bodyStart;
                            List<object?> inner = [.. stack, item];
                            RenderBlock(tokens, ref cursor, inner, output, token.Value);
                            after = cursor;
                        }

                        if (after == bodyStart)
                        {
                            SkipBlock(tokens, ref after, token.Value);
                        }

                        index = after;
                        break;
                    }

                case TokenKind.SectionEnd:
                    if (endName is null || token.Value != endName)
                    {
                        throw new FormatException("Unbalanced section end: " + token.Value);
                    }

                    index++;
                    return;
            }
        }

        if (endName is not null)
        {
            throw new FormatException("Unclosed section: " + endName);
        }
    }

    private static void SkipBlock(List<Token> tokens, ref int index, string name)
    {
        int depth = 1;
        while (index < tokens.Count)
        {
            Token t = tokens[index++];
            if (t.Kind is TokenKind.SectionStart or TokenKind.InvertedStart)
            {
                depth++;
            }
            else if (t.Kind == TokenKind.SectionEnd && --depth == 0)
            {
                return;
            }
        }

        throw new FormatException("Unclosed section: " + name);
    }

    private static IEnumerable<object?> Enumerate(IEnumerable source)
    {
        foreach (object? item in source)
        {
            yield return item;
        }
    }

    private static object? Resolve(List<object?> stack, string path)
    {
        if (path == ".")
        {
            return stack[^1];
        }

        string[] parts = path.Split('.');
        for (int s = stack.Count - 1; s >= 0; s--)
        {
            if (stack[s] is IReadOnlyDictionary<string, object?> dictionary && dictionary.TryGetValue(parts[0], out object? current))
            {
                for (int p = 1; p < parts.Length && current is not null; p++)
                {
                    current = current is IReadOnlyDictionary<string, object?> next && next.TryGetValue(parts[p], out object? value) ? value : null;
                }

                return current;
            }
        }

        return null;
    }

    private static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        IReadOnlyDictionary<string, object?> => true,
        IEnumerable e => e.GetEnumerator().MoveNext(),
        _ => true,
    };

    private static string Format(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
