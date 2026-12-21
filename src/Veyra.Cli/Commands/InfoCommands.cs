using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Spectre.Console;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;

namespace Veyra.Cli.Commands;

internal static class InfoCommands
{
    public static Command VersionCommand(GlobalOptions globals)
    {
        var command = new Command("version", "Version, generator epoch and runtime");
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            return ctx.Ok(
                "version",
                j =>
                {
                    j.WriteString("version", Version.Text);
                    j.WriteNumber("generatorEpoch", RunService.GeneratorEpoch);
                    j.WriteString("runtime", System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                    j.WriteString("os", System.Runtime.InteropServices.RuntimeInformation.OSDescription);
                },
                () => ctx.Console.WriteLine($"veyra {Version.Text} (generator epoch {RunService.GeneratorEpoch}) on {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}"));
        });
        return command;
    }

    public static Command Blueprint(GlobalOptions globals)
    {
        var command = new Command("blueprint", "Environment blueprints");
        var list = new Command("list", "List blueprints");
        list.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            return ctx.Ok(
                "blueprint list",
                j =>
                {
                    j.WriteStartArray("blueprints");
                    WriteBlueprint(j);
                    j.WriteEndArray();
                },
                () => ctx.Console.WriteLine("veyra.core/small-business  Small business: one domain controller, one remote desktop server, an edge firewall, a network sensor and 8-60 workstations"));
        });
        var show = new Command("show", "Show one blueprint");
        var id = new Argument<string>("id");
        show.Arguments.Add(id);
        show.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            if (RunCommands.StripPack(result.GetValue(id)!) != RunSpecification.BlueprintId)
            {
                return ctx.Fail("blueprint show", ExitCodes.NotFound, "VY4002", "Unknown blueprint: " + result.GetValue(id));
            }

            return ctx.Ok(
                "blueprint show",
                j =>
                {
                    j.WritePropertyName("blueprint");
                    WriteBlueprint(j);
                },
                () =>
                {
                    ctx.Console.WriteLine("veyra.core/small-business");
                    ctx.Console.WriteLine("  Parameters: employees (8-60, default 25). Time zone America/Chicago, domain generated from a fictional company name.");
                    ctx.Console.WriteLine("  Hosts: domain controller (DNS), remote desktop server, pfSense edge firewall (RDP forwarded from the Internet), Zeek sensor, workstations.");
                    ctx.Console.WriteLine("  Scenarios: " + string.Join(", ", ScenarioIds.All));
                });
        });
        command.Subcommands.Add(list);
        command.Subcommands.Add(show);
        return command;
    }

    public static Command Scenario(GlobalOptions globals)
    {
        var command = new Command("scenario", "Scenarios");
        var list = new Command("list", "List scenarios");
        list.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            return ctx.Ok(
                "scenario list",
                j =>
                {
                    j.WriteStartArray("scenarios");
                    foreach (string id in ScenarioIds.All)
                    {
                        j.WriteStartObject();
                        j.WriteString("id", "veyra.core/" + id);
                        j.WriteString("title", ScenarioContent.Title(id));
                        j.WriteString("blueprint", "veyra.core/" + RunSpecification.BlueprintId);
                        j.WriteEndObject();
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    var table = new Table();
                    table.AddColumn("Scenario");
                    table.AddColumn("Title");
                    foreach (string id in ScenarioIds.All)
                    {
                        table.AddRow(Text.Escape(id), Text.Escape(ScenarioContent.Title(id)));
                    }

                    ctx.Console.Write(table);
                });
        });
        var show = new Command("show", "Show a scenario");
        var id = new Argument<string>("id");
        var instructor = new Option<bool>("--instructor") { Description = "Include the answer-relevant description" };
        show.Arguments.Add(id);
        show.Options.Add(instructor);
        show.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            string scenarioId = RunCommands.StripPack(result.GetValue(id)!);
            if (!ScenarioIds.All.Contains(scenarioId))
            {
                return ctx.Fail("scenario show", ExitCodes.NotFound, "VY4003", "Unknown scenario: " + result.GetValue(id));
            }

            bool spoilers = result.GetValue(instructor);
            return ctx.Ok(
                "scenario show",
                j =>
                {
                    j.WriteString("id", "veyra.core/" + scenarioId);
                    j.WriteString("title", ScenarioContent.Title(scenarioId));
                    if (spoilers)
                    {
                        j.WriteString("summary", ScenarioContent.Summary(scenarioId));
                    }
                },
                () =>
                {
                    ctx.Console.MarkupLine($"[bold]{Text.Escape(ScenarioContent.Title(scenarioId))}[/]  ({Text.Escape(scenarioId)})");
                    ctx.Console.WriteLine(spoilers ? ScenarioContent.Summary(scenarioId) : "Use --instructor to show the full description (it reveals the answer).");
                });
        });
        var test = new Command("test", "Generate a small run of the scenario and check its validation reports");
        var testId = new Argument<string>("id");
        test.Arguments.Add(testId);
        test.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            string scenarioId = RunCommands.StripPack(result.GetValue(testId)!);
            if (!ScenarioIds.All.Contains(scenarioId))
            {
                return ctx.Fail("scenario test", ExitCodes.NotFound, "VY4003", "Unknown scenario: " + result.GetValue(testId));
            }

            var spec = new RunSpecification(1, scenarioId, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 3, 12, 1);
            var collector = new ValidationCollector(new NullOutput());
            RunSummary summary = RunGenerator.Generate(spec, collector);
            int errors = collector.BuildReports(summary).Sum(r => r.Errors);
            return ctx.Ok(
                "scenario test",
                j =>
                {
                    j.WriteString("scenario", scenarioId);
                    j.WriteNumber("errors", errors);
                },
                () => ctx.Console.MarkupLine($"{(errors == 0 ? "[green]✔[/]" : "[red]✖[/]")} {Text.Escape(scenarioId)}: {errors} validation error(s)"),
                errors == 0 ? ExitCodes.Success : ExitCodes.ValidationFailed);
        });
        command.Subcommands.Add(list);
        command.Subcommands.Add(show);
        command.Subcommands.Add(test);
        return command;
    }

    public static Command Content(GlobalOptions globals)
    {
        var command = new Command("content", "Content packs");
        var list = new Command("list", "List content");
        list.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            return ctx.Ok(
                "content list",
                j =>
                {
                    j.WriteStartArray("packs");
                    j.WriteStartObject();
                    j.WriteString("id", "veyra.core");
                    j.WriteString("version", "1.0.0-phase1");
                    j.WriteString("source", "builtin");
                    j.WriteStartArray("scenarios");
                    foreach (string id in ScenarioIds.All)
                    {
                        j.WriteStringValue(id);
                    }

                    j.WriteEndArray();
                    j.WriteStartArray("sources");
                    foreach (string source in _sources)
                    {
                        j.WriteStringValue(source);
                    }

                    j.WriteEndArray();
                    j.WriteStartArray("formats");
                    foreach (string format in ExportFormatIds.All)
                    {
                        j.WriteStringValue(format);
                    }

                    j.WriteEndArray();
                    j.WriteEndObject();
                    j.WriteEndArray();
                },
                () =>
                {
                    ctx.Console.WriteLine("veyra.core 1.0.0-phase1 (builtin; data tables are compiled into the library in Phase 1)");
                    ctx.Console.WriteLine("  scenarios: " + string.Join(", ", ScenarioIds.All));
                    ctx.Console.WriteLine("  sources:   " + string.Join(", ", _sources));
                    ctx.Console.WriteLine("  formats:   " + string.Join(", ", ExportFormatIds.All));
                });
        });
        var validate = new Command("validate", "Validate packs or a folder (Phase 1: the built-in pack only)");
        var path = new Argument<string?>("path") { Arity = ArgumentArity.ZeroOrOne };
        validate.Arguments.Add(path);
        validate.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            if (result.GetValue(path) is { Length: > 0 } p)
            {
                return ctx.Fail("content validate", ExitCodes.Usage, "VY2011", "Loading external content packs is not part of Phase 1: " + p, "Only the built-in veyra.core pack is available.");
            }

            return ctx.Ok("content validate", j => j.WriteBoolean("valid", true), () => ctx.Console.MarkupLine("[green]✔[/] veyra.core (builtin) is valid"));
        });
        command.Subcommands.Add(list);
        command.Subcommands.Add(validate);
        return command;
    }

    public static Command Settings(GlobalOptions globals)
    {
        var command = new Command("settings", "User settings (settings.json in the data directory)");
        var list = new Command("list", "List settings");
        list.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            SortedDictionary<string, string> values = Load(ctx);
            return ctx.Ok(
                "settings list",
                j =>
                {
                    j.WriteStartObject("settings");
                    foreach ((string k, string v) in values)
                    {
                        j.WriteString(k, v);
                    }

                    j.WriteEndObject();
                },
                () =>
                {
                    if (values.Count == 0)
                    {
                        ctx.Console.WriteLine("(no settings set)");
                    }

                    foreach ((string k, string v) in values)
                    {
                        ctx.Console.WriteLine(k + " = " + v);
                    }
                });
        });
        var get = new Command("get", "Get a setting");
        var key = new Argument<string>("key");
        get.Arguments.Add(key);
        get.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            SortedDictionary<string, string> values = Load(ctx);
            string name = result.GetValue(key)!;
            if (!values.TryGetValue(name, out string? value))
            {
                return ctx.Fail("settings get", ExitCodes.NotFound, "VY4004", "Setting not set: " + name);
            }

            return ctx.Ok("settings get", j => j.WriteString(name, value), () => ctx.Console.WriteLine(value));
        });
        var set = new Command("set", "Set a setting");
        var setKey = new Argument<string>("key");
        var setValue = new Argument<string>("value");
        set.Arguments.Add(setKey);
        set.Arguments.Add(setValue);
        set.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            SortedDictionary<string, string> values = Load(ctx);
            values[result.GetValue(setKey)!] = result.GetValue(setValue)!;
            Save(ctx, values);
            return ctx.Ok("settings set", j => j.WriteString(result.GetValue(setKey)!, result.GetValue(setValue)!), () => ctx.Console.MarkupLine("[green]✔[/] saved"));
        });
        command.Subcommands.Add(list);
        command.Subcommands.Add(get);
        command.Subcommands.Add(set);
        return command;
    }

    public static Command Doctor(GlobalOptions globals)
    {
        var command = new Command("doctor", "Check the environment and data directory");
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            List<(string Name, bool Ok, string Detail)> checks = [];
            try
            {
                Directory.CreateDirectory(ctx.DataDirectory);
                string probe = Path.Combine(ctx.DataDirectory, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                checks.Add(("data directory writable", true, ctx.DataDirectory));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                checks.Add(("data directory writable", false, ex.Message));
            }

            try
            {
                using var catalog = RunCatalog.Open(ctx.CatalogPath);
                checks.Add(("SQLite catalog opens", true, ctx.CatalogPath));
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or DllNotFoundException)
            {
                checks.Add(("SQLite catalog opens", false, ex.Message));
            }

            var spec = new RunSpecification(1, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 1, 8, 0);
            var collector = new ValidationCollector(new NullOutput());
            RunSummary summary = RunGenerator.Generate(spec, collector);
            checks.Add(("generator self-test", collector.BuildReports(summary).Sum(r => r.Errors) == 0, "one-day run validated"));
            checks.Add(("terminal", true, Console.IsOutputRedirected ? "redirected" : "interactive"));
            bool allOk = checks.All(c => c.Ok);
            return ctx.Ok(
                "doctor",
                j =>
                {
                    j.WriteStartArray("checks");
                    foreach ((string name, bool ok, string detail) in checks)
                    {
                        j.WriteStartObject();
                        j.WriteString("name", name);
                        j.WriteBoolean("ok", ok);
                        j.WriteString("detail", detail);
                        j.WriteEndObject();
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    foreach ((string name, bool ok, string detail) in checks)
                    {
                        ctx.Console.MarkupLine($"{(ok ? "[green]✔[/]" : "[red]✖[/]")} {Text.Escape(name)}: {Text.Escape(detail)}");
                    }
                },
                allOk ? ExitCodes.Success : ExitCodes.Failed);
        });
        return command;
    }

    public static Command Completion(GlobalOptions globals, Func<RootCommand> root)
    {
        var shell = new Argument<string>("shell") { Description = "bash, zsh, fish or pwsh" };
        shell.AcceptOnlyFromAmong("bash", "zsh", "fish", "pwsh");
        var command = new Command("completion", "Print a completion script");
        command.Arguments.Add(shell);
        command.SetAction(result =>
        {
            RootCommand tree = root();
            string words = string.Join(' ', tree.Subcommands.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal));
            string script = result.GetValue(shell) switch
            {
                "bash" => "_veyra() { COMPREPLY=( $(compgen -W \"" + words + "\" -- \"${COMP_WORDS[COMP_CWORD]}\") ); }\ncomplete -F _veyra veyra\n",
                "zsh" => "#compdef veyra\n_arguments '1: :(" + words + ")'\n",
                "fish" => "complete -c veyra -f -a \"" + words + "\"\n",
                _ => "Register-ArgumentCompleter -Native -CommandName veyra -ScriptBlock { param($wordToComplete) '" + words.Replace(" ", "','", StringComparison.Ordinal) + "' | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object { [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_) } }\n",
            };
            Console.Out.Write(script);
            return ExitCodes.Success;
        });
        return command;
    }

    private static readonly string[] _sources = ["windows.security", "windows.sysmon", "windows.terminalservices", "windows.system", "dns.zeek", "firewall.pfsense"];

    private static void WriteBlueprint(Utf8JsonWriter j)
    {
        j.WriteStartObject();
        j.WriteString("id", "veyra.core/small-business");
        j.WriteString("title", "Small business");
        j.WriteStartArray("scenarios");
        foreach (string id in ScenarioIds.All)
        {
            j.WriteStringValue("veyra.core/" + id);
        }

        j.WriteEndArray();
        j.WriteEndObject();
    }

    private static SortedDictionary<string, string> Load(CliContext ctx)
    {
        SortedDictionary<string, string> values = new(StringComparer.Ordinal);
        string path = Path.Combine(ctx.DataDirectory, "settings.json");
        if (File.Exists(path))
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (JsonProperty p in document.RootElement.EnumerateObject())
            {
                if (p.Name != "format")
                {
                    values[p.Name] = p.Value.GetString() ?? string.Empty;
                }
            }
        }

        return values;
    }

    private static void Save(CliContext ctx, SortedDictionary<string, string> values)
    {
        Directory.CreateDirectory(ctx.DataDirectory);
        using var stream = new MemoryStream();
        using (var j = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            j.WriteStartObject();
            j.WriteString("format", "veyra.settings/1");
            foreach ((string k, string v) in values)
            {
                j.WriteString(k, v);
            }

            j.WriteEndObject();
        }

        File.WriteAllText(Path.Combine(ctx.DataDirectory, "settings.json"), Encoding.UTF8.GetString(stream.ToArray()) + "\n");
    }
}

internal sealed class NullOutput : Veyra.Core.Telemetry.ISimulationOutput
{
    public void DeclareSink(Veyra.Core.Telemetry.SinkInfo sink)
    {
    }

    public void Write(Veyra.Core.Telemetry.SinkInfo sink, Veyra.Core.Simulation.SequencedRecord<Veyra.Core.Telemetry.TelemetryRecord> record, Veyra.Core.Telemetry.ProvenanceEntry provenance)
    {
    }

    public void Complete()
    {
    }
}
