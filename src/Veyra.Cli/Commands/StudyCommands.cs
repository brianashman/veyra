using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Spectre.Console;
using Veyra.Core.Scenarios;
using Veyra.Infrastructure.Runs;

namespace Veyra.Cli.Commands;

/// <summary>Commands for people who are new to Veyra: presets, a one-command start and a reader for a run's exercise.</summary>
internal static class StudyCommands
{
    public static Command Quickstart(GlobalOptions globals, Func<RootCommand> root)
    {
        var preset = new Argument<string>("preset") { Description = "Preset to use (see `veyra preset list`)", DefaultValueFactory = _ => "password-spray" };
        var command = new Command("quickstart", "Make your first run with one command and see what to do next");
        command.Arguments.Add(preset);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            List<string> args = ["generate", "--preset", result.GetValue(preset)!, "--data-dir", ctx.DataDirectory, "--output", ctx.Json ? "json" : "text", "--progress", ctx.Progress];
            if (ctx.Quiet)
            {
                args.Add("--quiet");
            }

            if (result.GetValue(globals.NoColor))
            {
                args.Add("--no-color");
            }

            return root().Parse(args).Invoke();
        });
        return command;
    }

    public static Command Presets(GlobalOptions globals)
    {
        var command = new Command("preset", "Ready-made and saved settings for `generate`");
        command.Subcommands.Add(PresetList(globals));
        command.Subcommands.Add(PresetShow(globals));
        command.Subcommands.Add(PresetSave(globals));
        command.Subcommands.Add(PresetDelete(globals));
        return command;
    }

    public static Command Study(GlobalOptions globals)
    {
        var run = new Argument<string>("run") { Description = "Run id, prefix, folder path or `last`", DefaultValueFactory = _ => "last" };
        var hints = new Option<bool>("--hints") { Description = "Show the hints" };
        var answers = new Option<bool>("--answers") { Description = "Show the answers (spoilers)" };
        var command = new Command("study", "Read a run's briefing and questions in the terminal");
        command.Arguments.Add(run);
        command.Options.Add(hints);
        command.Options.Add(answers);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("study", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run), "Make one with `veyra quickstart`.");
            }

            string directory = found.Value.Directory;
            string briefingPath = Path.Combine(directory, "learner", "briefing.md");
            string questionsPath = Path.Combine(directory, "learner", "questions.json");
            string keyPath = Path.Combine(directory, "instructor", "answer-key.json");
            bool showHints = result.GetValue(hints);
            bool showAnswers = result.GetValue(answers);
            if (!File.Exists(briefingPath) || !File.Exists(questionsPath) || (showAnswers && !File.Exists(keyPath)))
            {
                return ctx.Fail("study", ExitCodes.NotFound, "VY4008", "This run folder has no " + (File.Exists(briefingPath) && File.Exists(questionsPath) ? "answer key." : "learner material."));
            }

            string briefing = File.ReadAllText(briefingPath);
            using var document = JsonDocument.Parse(File.ReadAllBytes(questionsPath));
            Dictionary<string, (string Value, string Explanation)> key = showAnswers ? ReadAnswers(keyPath) : [];
            ImmutableArray<JsonElement> questions = [.. document.RootElement.GetProperty("questions").EnumerateArray()];
            string exports = Path.Combine(directory, "exports");
            return ctx.Ok(
                "study",
                j =>
                {
                    j.WriteString("run", found.Value.Entry.Folder);
                    j.WriteString("briefing", briefing);
                    j.WriteString("logs", exports);
                    j.WriteStartArray("questions");
                    foreach (JsonElement q in questions)
                    {
                        string id = q.GetProperty("id").GetString()!;
                        j.WriteStartObject();
                        foreach (JsonProperty p in q.EnumerateObject().Where(p => showHints || p.Name != "hints"))
                        {
                            p.WriteTo(j);
                        }

                        if (key.TryGetValue(id, out (string Value, string Explanation) answer))
                        {
                            j.WriteString("answer", answer.Value);
                            j.WriteString("explanation", answer.Explanation);
                        }

                        j.WriteEndObject();
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    CliContext.Line(briefing.TrimEnd());
                    CliContext.Line();
                    CliContext.Line("## Questions");
                    int number = 1;
                    foreach (JsonElement q in questions)
                    {
                        CliContext.Line();
                        CliContext.Line(number++.ToString(CultureInfo.InvariantCulture) + ". " + q.GetProperty("prompt").GetString());
                        if (AnswerFormat(q.GetProperty("type").GetString()) is { } format)
                        {
                            CliContext.Line("     (" + format + ")");
                        }

                        Dictionary<string, string> options = [];
                        if (q.TryGetProperty("options", out JsonElement choices))
                        {
                            foreach (JsonElement choice in choices.EnumerateArray())
                            {
                                options[choice.GetProperty("id").GetString()!] = choice.GetProperty("text").GetString()!;
                                CliContext.Line("     " + choice.GetProperty("id").GetString() + ") " + choice.GetProperty("text").GetString());
                            }
                        }

                        if (q.TryGetProperty("hints", out JsonElement list))
                        {
                            foreach (JsonElement hint in list.EnumerateArray())
                            {
                                CliContext.Line(showHints ? "     hint: " + hint.GetProperty("text").GetString() : "     (hint available)");
                                if (!showHints)
                                {
                                    break;
                                }
                            }
                        }

                        if (key.TryGetValue(q.GetProperty("id").GetString()!, out (string Value, string Explanation) answer))
                        {
                            CliContext.Line("     answer: " + answer.Value + (options.TryGetValue(answer.Value, out string? text) ? ") " + text : string.Empty));
                            if (answer.Explanation.Length > 0)
                            {
                                CliContext.Line("     why: " + answer.Explanation);
                            }
                        }
                    }

                    CliContext.Line();
                    CliContext.Line("Logs: " + exports);
                    if (!showHints || !showAnswers)
                    {
                        CliContext.Line("Stuck? Add " + (showHints ? string.Empty : "--hints") + (showHints || showAnswers ? string.Empty : ", or ") + (showAnswers ? string.Empty : "--answers to see the solution") + ".");
                    }
                });
        });
        return command;
    }

    private static string? AnswerFormat(string? type) => type switch
    {
        "account" => "answer with an account name",
        "ipAddress" => "answer with an IP address",
        "misconfiguration" => "describe it in your own words; the answer key uses a short code",
        _ => null,
    };

    private static Dictionary<string, (string Value, string Explanation)> ReadAnswers(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var byRef = document.RootElement.GetProperty("answers").EnumerateArray().ToDictionary(a => a.GetProperty("ref").GetString()!, a => a.GetProperty("explanation").GetString() ?? string.Empty, StringComparer.Ordinal);
        return document.RootElement.GetProperty("questions").EnumerateArray().ToDictionary(
            q => q.GetProperty("id").GetString()!,
            q => (q.GetProperty("answer").GetString() ?? string.Empty, byRef.GetValueOrDefault(q.GetProperty("ref").GetString()!, string.Empty)),
            StringComparer.Ordinal);
    }

    private static Command PresetList(GlobalOptions globals)
    {
        var command = new Command("list", "List built-in and saved presets");
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            if (!TryLoad(ctx, "preset list", out ImmutableArray<Preset> presets, out int failure))
            {
                return failure;
            }

            return ctx.Ok(
                "preset list",
                j =>
                {
                    j.WriteStartArray("presets");
                    foreach (Preset p in presets)
                    {
                        PresetStore.Write(j, p);
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    var table = new Table();
                    table.AddColumn(new TableColumn("Preset").NoWrap());
                    table.AddColumn(new TableColumn("Purpose").NoWrap());
                    table.AddColumn(new TableColumn("Size").NoWrap());
                    table.AddColumn("What you get");
                    foreach (Preset p in presets)
                    {
                        table.AddRow(Text.Escape(p.Name), Text.Escape(p.Purpose), $"{p.Employees} people, {p.Days} d", Text.Escape(p.Description));
                    }

                    ctx.Console.Write(table);
                    CliContext.Line("Use one:  veyra generate --preset password-spray");
                    CliContext.Line("Change it: veyra generate --preset password-spray --employees 20");
                });
        });
        return command;
    }

    private static Command PresetShow(GlobalOptions globals)
    {
        var name = new Argument<string>("name");
        var command = new Command("show", "Show a preset and the command it stands for");
        command.Arguments.Add(name);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            if (!TryLoad(ctx, "preset show", out ImmutableArray<Preset> presets, out int failure))
            {
                return failure;
            }

            Preset? preset = presets.FirstOrDefault(p => p.Name.Equals(result.GetValue(name), StringComparison.OrdinalIgnoreCase));
            if (preset is null)
            {
                return NotFound(ctx, "preset show", result.GetValue(name)!, presets);
            }

            return ctx.Ok(
                "preset show",
                j =>
                {
                    j.WritePropertyName("preset");
                    PresetStore.Write(j, preset);
                    j.WriteString("command", CommandLineOf(preset));
                },
                () =>
                {
                    CliContext.Line(preset.Name + (preset.BuiltIn ? " (built-in)" : " (yours)") + ": " + preset.Description);
                    CliContext.Line("Same as:");
                    CliContext.Line("  " + CommandLineOf(preset));
                });
        });
        return command;
    }

    private static Command PresetSave(GlobalOptions globals)
    {
        var name = new Argument<string>("name") { Description = "Lower-case letters, digits and '-'" };
        var from = new Option<string>("--from") { Description = "Run whose settings to save", DefaultValueFactory = _ => "last" };
        var description = new Option<string>("--description") { Description = "A note for `preset list`" };
        var keepSeed = new Option<bool>("--keep-seed") { Description = "Also save the seed, so the preset always makes the same data" };
        var command = new Command("save", "Save the settings of a run as your own preset");
        command.Arguments.Add(name);
        command.Options.Add(from);
        command.Options.Add(description);
        command.Options.Add(keepSeed);
        command.SetAction(result =>
        {
            const string Cmd = "preset save";
            CliContext ctx = globals.Context(result);
            string wanted = result.GetValue(name)!;
            if (!PresetStore.IsValidName(wanted))
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2015", "A preset name uses lower-case letters, digits and '-' (at most 40): " + wanted);
            }

            if (!TryLoad(ctx, Cmd, out ImmutableArray<Preset> presets, out int failure))
            {
                return failure;
            }

            Preset? existing = presets.FirstOrDefault(p => p.Name == wanted);
            if (existing is { BuiltIn: true })
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2016", "'" + wanted + "' is a built-in preset. Choose another name.");
            }

            if (existing is not null && !ctx.Yes)
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2017", "You already have a preset named '" + wanted + "'.", "Add --yes to replace it.");
            }

            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(from)!);
            if (found is null)
            {
                return ctx.Fail(Cmd, ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(from), "Generate a run you like first, then save it.");
            }

            RunSpecification spec = SpecReader.Read(found.Value.Directory);
            var preset = new Preset(
                wanted,
                "saved",
                result.GetValue(description) is { Length: > 0 } text ? text : "Saved from " + found.Value.Entry.Folder,
                spec.ScenarioId,
                spec.Employees,
                spec.Days,
                spec.WarmUpDays,
                spec.PostureId is { } posture ? RunCommands.StripPack(posture) : null,
                ReadExports(found.Value.Directory),
                [],
                spec.Parameters.IsDefaultOrEmpty ? [] : [.. spec.Parameters.Select(p => p.Key + "=" + p.Value)],
                result.GetValue(keepSeed) ? spec.Seed : null,
                false);
            PresetStore.SaveUser(ctx.DataDirectory, presets.Where(p => !p.BuiltIn && p.Name != wanted).Append(preset));
            return ctx.Ok(
                Cmd,
                j =>
                {
                    j.WritePropertyName("preset");
                    PresetStore.Write(j, preset);
                },
                () => CliContext.Line("Saved. Use it with: veyra generate --preset " + wanted));
        });
        return command;
    }

    private static Command PresetDelete(GlobalOptions globals)
    {
        var name = new Argument<string>("name");
        var command = new Command("delete", "Delete one of your presets (runs are not affected)");
        command.Arguments.Add(name);
        command.SetAction(result =>
        {
            const string Cmd = "preset delete";
            CliContext ctx = globals.Context(result);
            if (!TryLoad(ctx, Cmd, out ImmutableArray<Preset> presets, out int failure))
            {
                return failure;
            }

            string wanted = result.GetValue(name)!;
            Preset? preset = presets.FirstOrDefault(p => p.Name == wanted);
            if (preset is null)
            {
                return NotFound(ctx, Cmd, wanted, presets);
            }

            if (preset.BuiltIn)
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2016", "'" + wanted + "' is a built-in preset and cannot be deleted.");
            }

            PresetStore.SaveUser(ctx.DataDirectory, presets.Where(p => !p.BuiltIn && p.Name != wanted));
            return ctx.Ok(Cmd, j => j.WriteString("deleted", wanted), () => CliContext.Line("Deleted preset " + wanted + "."));
        });
        return command;
    }

    /// <summary>Reports an unknown preset with the names that exist.</summary>
    internal static int NotFound(CliContext ctx, string command, string name, IEnumerable<Preset> presets)
        => ctx.Fail(command, ExitCodes.NotFound, "VY2018", "Unknown preset: " + name, "Available: " + string.Join(", ", presets.Select(p => p.Name)));

    /// <summary>Loads the presets, or reports a damaged presets file.</summary>
    internal static bool TryLoad(CliContext ctx, string command, out ImmutableArray<Preset> presets, out int exitCode)
    {
        try
        {
            presets = PresetStore.All(ctx.DataDirectory);
            exitCode = ExitCodes.Success;
            return true;
        }
        catch (InvalidDataException ex)
        {
            presets = [];
            exitCode = ctx.Fail(command, ExitCodes.Failed, "VY2019", ex.Message, "Fix or delete the file; built-in presets are not stored in it.");
            return false;
        }
    }

    private static ImmutableArray<string> ReadExports(string directory)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "run.json")));
        return [.. document.RootElement.GetProperty("outputs").EnumerateArray()
            .Select(o => o.GetString()!.Split('/'))
            .Where(p => p.Length == 3 && p[0] == "exports")
            .Select(p => p[1] + ":" + p[2])];
    }

    private static string CommandLineOf(Preset p)
    {
        List<string> parts = ["veyra generate -s " + p.Scenario, "--employees " + p.Employees, "--days " + p.Days, "--warm-up-days " + p.WarmUpDays];
        if (p.Posture is not null)
        {
            parts.Add("--posture " + p.Posture);
        }

        parts.AddRange(p.Parameters.Select(x => "-p " + x));
        parts.AddRange(p.Exports.Select(x => "--export " + x));
        parts.AddRange(p.Bundles.Select(x => "--bundle " + x));
        if (p.Seed is { } seed)
        {
            parts.Add("--seed " + seed.ToString(CultureInfo.InvariantCulture));
        }

        return string.Join(' ', parts);
    }
}
