using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Veyra.Cli;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Cli;

/// <summary>CLI-AT-1: every Phase 1 command and option exists with its documented name, aliases and default (command-tree snapshot).</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Cli)]
public sealed class CommandTreeSnapshotTests
{
    private static readonly string[] _phase1TopLevel = ["blueprint", "bundle", "completion", "content", "doctor", "export", "generate", "preset", "quickstart", "runs", "scenario", "settings", "study", "validate", "version"];

    [Fact]
    public void Command_Tree_Matches_The_Snapshot()
    {
        RootCommand root = Program.Build();
        var text = new StringBuilder();
        Describe(root, 0, text);
        SnapshotVerifier.Verify(text.ToString());
    }

    [Fact]
    public void Every_Phase1_Command_Family_Is_Registered_And_Out_Of_Scope_Ones_Are_Not()
    {
        RootCommand root = Program.Build();
        root.Subcommands.Select(c => c.Name).Order().Should().Equal(_phase1TopLevel);
    }

    [Fact]
    public void Global_Options_Are_Recursive_And_Documented()
    {
        RootCommand root = Program.Build();
        string[] globals = ["--data-dir", "--output", "--progress", "--no-color", "--no-input", "--yes", "--quiet", "--verbose", "--log-level", "--content"];
        root.Options.Where(o => globals.Contains(o.Name)).Select(o => o.Name).Should().BeEquivalentTo(globals);
        root.Options.Where(o => globals.Contains(o.Name)).Should().OnlyContain(o => o.Recursive && !string.IsNullOrEmpty(o.Description));
    }

    private static void Describe(Command command, int depth, StringBuilder text)
    {
        string indent = new(' ', depth * 2);
        text.Append(indent).Append(depth == 0 ? "veyra" : command.Name);
        if (command.Aliases.Count > 0)
        {
            text.Append(" (aliases: ").Append(string.Join(", ", command.Aliases.Order())).Append(')');
        }

        text.Append('\n');
        foreach (Argument argument in command.Arguments)
        {
            text.Append(indent).Append("  <").Append(argument.Name).Append(": ").Append(argument.ValueType.Name).Append(argument.Arity.MinimumNumberOfValues == 0 ? ", optional" : string.Empty).Append(argument.Arity.MaximumNumberOfValues > 1 ? ", many" : string.Empty).Append(">\n");
        }

        foreach (Option option in command.Options.OrderBy(o => o.Name, System.StringComparer.Ordinal))
        {
            List<string> names = [option.Name, .. option.Aliases.Order(System.StringComparer.Ordinal)];
            text.Append(indent).Append("  ").Append(string.Join(" | ", names.Distinct())).Append(" : ").Append(option.ValueType.Name);
            if (option.Recursive)
            {
                text.Append(" [global]");
            }

            if (option.HasDefaultValue && option.ValueType != typeof(bool))
            {
                text.Append(" = ").Append(DefaultOf(option));
            }

            text.Append('\n');
        }

        foreach (Command child in command.Subcommands.OrderBy(c => c.Name, System.StringComparer.Ordinal))
        {
            Describe(child, depth + 1, text);
        }
    }

    private static string DefaultOf(Option option)
    {
        if (option.Name == "--data-dir")
        {
            return "<platform data directory>";
        }

        System.Reflection.MethodInfo? method = option.GetType().GetMethod("GetDefaultValue", System.Type.EmptyTypes);
        object? value = method?.Invoke(option, null);
        return value switch
        {
            null => "<none>",
            System.Array array => string.Join(",", array.Cast<object>()),
            _ => System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "<none>",
        };
    }
}
