using Spectre.Console;
using System;
using System.CommandLine;
using System.IO;
using System.Linq;
using Veyra.Application.Runs;
using Veyra.Content.Catalog;
using Veyra.Content.Reading;
using Veyra.Core.Validation;
using Veyra.Exporters;
using Veyra.Infrastructure;

namespace Veyra.Cli.Commands;

internal static class ContentCommands
{
    public static Command Build(GlobalOptions globals)
    {
        var command = new Command("content", "Content packs");
        command.Subcommands.Add(List(globals));
        command.Subcommands.Add(Show(globals));
        command.Subcommands.Add(Validate(globals));
        return command;
    }

    private static Command List(GlobalOptions globals)
    {
        var list = new Command("list", "List the built-in pack and its items");
        list.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            ContentCatalog catalog = BuiltInContent.Catalog;
            return ctx.Ok(
                "content list",
                j =>
                {
                    j.WriteStartArray("packs");
                    j.WriteStartObject();
                    j.WriteString("id", catalog.PackId);
                    j.WriteString("version", catalog.Version);
                    j.WriteString("digest", catalog.Digest);
                    j.WriteString("source", catalog.Source);
                    j.WriteStartArray("datasets");
                    foreach (string id in catalog.Datasets.Keys.Order(StringComparer.Ordinal))
                    {
                        j.WriteStringValue(id);
                    }

                    j.WriteEndArray();
                    j.WriteStartArray("scenarios");
                    foreach (ScenarioDescription s in catalog.Scenarios)
                    {
                        j.WriteStringValue(s.Id);
                    }

                    j.WriteEndArray();
                    j.WriteStartArray("formats");
                    foreach (string f in ExportFormatIds.All)
                    {
                        j.WriteStringValue(f);
                    }

                    j.WriteEndArray();
                    j.WriteEndObject();
                    j.WriteEndArray();
                },
                () =>
                {
                    ctx.Console.WriteLine($"{catalog.PackId} {catalog.Version} ({catalog.Source}) {catalog.Digest[..19]}...");
                    ctx.Console.WriteLine("  datasets:  " + string.Join(", ", catalog.Datasets.Keys.Order(StringComparer.Ordinal).Select(k => k[(catalog.PackId.Length + 1)..])));
                    ctx.Console.WriteLine("  scenarios: " + string.Join(", ", catalog.Scenarios.Select(s => s.Name)));
                });
        });
        return list;
    }

    private static Command Show(GlobalOptions globals)
    {
        var id = new Argument<string>("id") { Description = "A dataset or scenario id, for example veyra.core/surnames.en-US" };
        var show = new Command("show", "Describe one content item");
        show.Arguments.Add(id);
        show.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            string wanted = result.GetValue(id)!;
            ContentCatalog catalog = BuiltInContent.Catalog;
            if (catalog.Datasets.TryGetValue(wanted, out ContentDataset? dataset))
            {
                return ctx.Ok(
                    "content show",
                    j =>
                    {
                        j.WriteString("id", dataset.Id);
                        j.WriteString("kind", "Dataset");
                        j.WriteNumber("rows", dataset.Rows.Length);
                        j.WriteStartArray("sample");
                        foreach (string value in dataset.Values.Take(5))
                        {
                            j.WriteStringValue(value);
                        }

                        j.WriteEndArray();
                    },
                    () => ctx.Console.WriteLine($"{dataset.Id}: Dataset, {dataset.Rows.Length} rows, columns {string.Join(", ", dataset.Columns)}; first rows: {string.Join(", ", dataset.Values.Take(5))}"));
            }

            ScenarioDescription? scenario = catalog.Scenarios.FirstOrDefault(s => s.Id == wanted);
            if (scenario is not null)
            {
                return ctx.Ok(
                    "content show",
                    j =>
                    {
                        j.WriteString("id", scenario.Id);
                        j.WriteString("kind", "Scenario");
                        j.WriteString("title", scenario.Title);
                        j.WriteString("family", scenario.Family);
                        j.WriteNumber("difficulty", scenario.Difficulty);
                        j.WriteNumber("questions", scenario.Questions.Length);
                    },
                    () => ctx.Console.WriteLine($"{scenario.Id}: Scenario '{scenario.Title}', family {scenario.Family}, difficulty {scenario.Difficulty}, {scenario.Questions.Length} questions"));
            }

            return ctx.Fail("content show", ExitCodes.NotFound, "VY4005", "No such content item: " + wanted);
        });
        return show;
    }

    private static Command Validate(GlobalOptions globals)
    {
        var path = new Argument<string?>("path") { Description = "A pack folder or .veyrapack file; the built-in pack when omitted", Arity = ArgumentArity.ZeroOrOne };
        var validate = new Command("validate", "Validate a content pack");
        validate.Arguments.Add(path);
        validate.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            string? target = result.GetValue(path);
            ContentLoadResult load;
            string label;
            if (string.IsNullOrEmpty(target))
            {
                load = BuiltInContent.Validate();
                label = "builtin:veyra.core";
            }
            else if (Directory.Exists(target))
            {
                label = Path.GetFullPath(target);
                load = ContentLoader.Load(new FolderContentSource(target), "cli");
            }
            else if (File.Exists(target))
            {
                label = Path.GetFullPath(target);
                using FileStream stream = File.OpenRead(target);
                ZipContentSourceOpenResult opened = ZipContentSource.Open(stream, label, leaveOpen: true);
                if (opened.Source is null)
                {
                    load = new ContentLoadResult(null, [.. opened.Diagnostics]);
                }
                else
                {
                    using ZipContentSource source = opened.Source;
                    load = ContentLoader.Load(source, "cli");
                }
            }
            else
            {
                return ctx.Fail("content validate", ExitCodes.NotFound, "VY4006", "Not found: " + target);
            }

            foreach (Diagnostic d in load.Diagnostics)
            {
                ctx.Diagnostic(new CliDiagnostic(d.Code, d.Severity.ToString().ToLowerInvariant(), d.Message + (d.Location is { } l ? " (" + l + ")" : string.Empty), d.Hint));
            }

            bool valid = load.Catalog is not null;
            return ctx.Ok(
                "content validate",
                j =>
                {
                    j.WriteString("source", label);
                    j.WriteBoolean("valid", valid);
                    if (load.Catalog is { } c)
                    {
                        j.WriteString("pack", c.PackId + "@" + c.Version);
                        j.WriteString("digest", c.Digest);
                    }
                },
                () =>
                {
                    if (valid)
                    {
                        ctx.Console.MarkupLine($"[green]✔[/] {Text.Escape(label)}: {Text.Escape(load.Catalog!.PackId)} {Text.Escape(load.Catalog.Version)} is valid ({load.Diagnostics.Length} diagnostics)");
                    }
                    else
                    {
                        ctx.Console.MarkupLine($"[red]✖[/] {Text.Escape(label)}: {load.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error)} error(s)");
                    }
                },
                valid ? ExitCodes.Success : ExitCodes.ValidationFailed);
        });
        return validate;
    }
}
