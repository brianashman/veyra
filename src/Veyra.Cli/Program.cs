using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using Veyra.Cli.Commands;
using Veyra.Core.Scenarios;

namespace Veyra.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 0)
        {
            args = ["--help"];
        }

        RootCommand root = Build();
        ParseResult parse = root.Parse(args);
        if (parse.Errors.Count > 0 && parse.Action is null || parse.Errors.Count > 0 && !args.Contains("--help") && !args.Contains("-h") && !args.Contains("-?"))
        {
            foreach (System.CommandLine.Parsing.ParseError error in parse.Errors)
            {
                Console.Error.WriteLine("error VY2000: " + Readable(error.Message));
            }

            if (Suggest(args, root.Subcommands.Select(c => c.Name)) is { } suggestion)
            {
                Console.Error.WriteLine("help: " + suggestion);
            }

            Console.Error.WriteLine("Run `veyra --help` for usage.");
            return ExitCodes.Usage;
        }

        return parse.Invoke();
    }

    /// <summary>Parser messages name .NET types; say what to type instead.</summary>
    internal static string Readable(string message)
    {
        int at = message.IndexOf(" as expected type 'System.", StringComparison.Ordinal);
        if (at < 0)
        {
            return message;
        }

        string kind = message[at..].Contains("UInt", StringComparison.Ordinal) ? "a whole number, 0 or more"
            : message[at..].Contains("Int", StringComparison.Ordinal) ? "a whole number" : "a valid value";
        return $"{message[..at]}. It needs {kind}.";
    }

    /// <summary>The likely slip behind a parse error: a misspelled command, or a scenario named without its option.</summary>
    internal static string? Suggest(string[] args, IEnumerable<string>? commands = null)
    {
        if (commands?.ToArray() is { } known && args.Length > 0 && !args[0].StartsWith('-') && !known.Contains(args[0])
            && Closest.To(args[0], known) is { } meant)
        {
            return $"Did you mean `veyra {meant}`?";
        }

        int named = Array.FindIndex(args, a => ScenarioIds.All.Contains(a));
        return args.Length > 1 && args[0] == "generate" && named > 0 && args[named - 1] != "--scenario"
            ? $"Name the scenario with its option: veyra generate --scenario {args[named]}"
            : null;
    }

    internal static RootCommand Build()
    {
        var globals = new GlobalOptions();
        var root = new RootCommand("Veyra generates synthetic security and IT telemetry for defensive training. All data is fictional.");
        globals.AddTo(root);
        root.Subcommands.Add(StudyCommands.Quickstart(globals, () => root));
        root.Subcommands.Add(StudyCommands.Presets(globals));
        root.Subcommands.Add(StudyCommands.Study(globals));
        root.Subcommands.Add(RunCommands.Generate(globals));
        root.Subcommands.Add(RunCommands.Export(globals));
        root.Subcommands.Add(RunCommands.Bundle(globals));
        root.Subcommands.Add(RunCommands.Validate(globals));
        root.Subcommands.Add(RunCommands.Runs(globals));
        root.Subcommands.Add(ContentCommands.Build(globals));
        root.Subcommands.Add(InfoCommands.Blueprint(globals));
        root.Subcommands.Add(InfoCommands.Scenario(globals));
        root.Subcommands.Add(InfoCommands.Settings(globals));
        root.Subcommands.Add(InfoCommands.Doctor(globals));
        root.Subcommands.Add(InfoCommands.Completion(globals, () => root));
        root.Subcommands.Add(InfoCommands.VersionCommand(globals));
        return root;
    }
}
