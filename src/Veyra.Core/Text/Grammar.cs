using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using Veyra.Core.Randomness;

namespace Veyra.Core.Text;

/// <summary>One weighted alternative of a grammar rule. Text may contain <c>&lt;rule&gt;</c> references and <c>{slot}</c> placeholders.</summary>
internal sealed record GrammarAlternative(string Text, double Weight);

/// <summary>A weighted context-free grammar. Expansion is deterministic for a random stream and bounded in depth and length.</summary>
internal sealed class Grammar
{
    public const int MaxDepth = 12;
    public const int MaxLength = 4096;

    public Grammar(string id, string start, ImmutableDictionary<string, ImmutableArray<GrammarAlternative>> rules)
    {
        Id = id;
        Start = start;
        Rules = rules;
    }

    public string Id { get; }

    public string Start { get; }

    public ImmutableDictionary<string, ImmutableArray<GrammarAlternative>> Rules { get; }

    public string Expand(DeterministicRandom random, IReadOnlyDictionary<string, string>? slots = null)
    {
        ArgumentNullException.ThrowIfNull(random);
        var output = new StringBuilder();
        ExpandRule(Start, random, slots, output, 0);
        return output.ToString();
    }

    private void ExpandRule(string name, DeterministicRandom random, IReadOnlyDictionary<string, string>? slots, StringBuilder output, int depth)
    {
        if (depth > MaxDepth || !Rules.TryGetValue(name, out ImmutableArray<GrammarAlternative> alternatives))
        {
            throw new InvalidOperationException("Grammar " + Id + " cannot expand rule " + name);
        }

        double total = 0;
        foreach (GrammarAlternative a in alternatives)
        {
            total += a.Weight;
        }

        double point = random.NextDouble() * total;
        GrammarAlternative chosen = alternatives[^1];
        double running = 0;
        foreach (GrammarAlternative a in alternatives)
        {
            running += a.Weight;
            if (point < running)
            {
                chosen = a;
                break;
            }
        }

        string text = chosen.Text;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '<')
            {
                int close = text.IndexOf('>', i);
                if (close > i)
                {
                    ExpandRule(text[(i + 1)..close], random, slots, output, depth + 1);
                    i = close + 1;
                    continue;
                }
            }
            else if (c == '{')
            {
                int close = text.IndexOf('}', i);
                if (close > i)
                {
                    string slot = text[(i + 1)..close];
                    if (slots is null || !slots.TryGetValue(slot, out string? value))
                    {
                        throw new InvalidOperationException("Grammar " + Id + " needs slot " + slot);
                    }

                    output.Append(value);
                    i = close + 1;
                    continue;
                }
            }

            output.Append(c);
            i++;
            if (output.Length > MaxLength)
            {
                throw new InvalidOperationException("Grammar " + Id + " exceeded the output length limit.");
            }
        }
    }
}
