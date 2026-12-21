using System;
using System.CommandLine;
using System.Linq;
using Veyra.Cli.Commands;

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
                Console.Error.WriteLine("error VY2000: " + error.Message);
            }

            Console.Error.WriteLine("Run `veyra --help` for usage.");
            return ExitCodes.Usage;
        }

        return parse.Invoke();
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
