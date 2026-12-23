using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Spectre.Console;
using Veyra.Application.Runs;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;

namespace Veyra.Cli.Commands;

internal static class RunCommands
{
    private const string DefaultBlueprint = "veyra.core/small-business";

    public static Command Generate(GlobalOptions globals)
    {
        var blueprint = new Option<string>("--blueprint", "-b") { Description = "Environment blueprint", DefaultValueFactory = _ => DefaultBlueprint };
        var scenario = new Option<string[]>("--scenario", "-s") { Description = "Scenario to include (Phase 1: exactly one)" };
        var employees = new Option<int>("--employees") { Description = "Number of employees (8 to 60)", DefaultValueFactory = _ => 25 };
        var days = new Option<int>("--days") { Description = "Window length in days (1 to 30)", DefaultValueFactory = _ => 7 };
        var warmUp = new Option<int>("--warm-up-days") { Description = "Simulated days before the window (0 to 14)", DefaultValueFactory = _ => 3 };
        var start = new Option<string>("--start") { Description = "First day of the window (yyyy-MM-dd, local to the organization)", DefaultValueFactory = _ => "2026-03-02" };
        var seed = new Option<ulong?>("--seed") { Description = "Seed (random if omitted; recorded in spec.json)" };
        var export = new Option<string[]>("--export") { Description = "Export as profile:format, for example native:evtx-xml (repeatable)" };
        var bundle = new Option<string[]>("--bundle") { Description = "Bundle to build after validation: learner or instructor (repeatable)" };
        var name = new Option<string>("--name") { Description = "Run name" };
        var allowProjected = new Option<bool>("--allow-projected-versions") { Description = "Allow a window that ends more than 90 days after a catalog's curated horizon (VY2101)" };
        var naturalDays = new Option<bool>("--natural-days") { Description = "Give people habits: their own hours, a lunch break, mistyped passwords, visits to a colleague's computer" };
        var param = new Option<string[]>("--param", "-p") { Description = "Scenario parameter as name=value, for example nights=3 (repeatable)" };
        var posture = new Option<string>("--posture") { Description = "Sensor posture (default: the blueprint's; see `veyra content list`)" };
        var dryRun = new Option<bool>("--dry-run") { Description = "Plan only: resolve inputs and print estimates" };
        var presetOption = new Option<string>("--preset") { Description = "Start from a preset (see `veyra preset list`); other options override it" };
        var command = new Command("generate", "Plan and run a generation");
        command.Aliases.Add("gen");
        foreach (Option o in new Option[] { blueprint, scenario, employees, days, warmUp, start, seed, export, bundle, name, posture, param, allowProjected, naturalDays, presetOption, dryRun })
        {
            command.Options.Add(o);
        }

        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            const string Cmd = "generate";
            Preset? preset = null;
            if (result.GetValue(presetOption) is { Length: > 0 } presetName)
            {
                if (!StudyCommands.TryLoad(ctx, Cmd, out ImmutableArray<Preset> presets, out int failure))
                {
                    return failure;
                }

                preset = presets.FirstOrDefault(p => p.Name.Equals(presetName, StringComparison.OrdinalIgnoreCase));
                if (preset is null)
                {
                    return StudyCommands.NotFound(ctx, Cmd, presetName, presets);
                }
            }

            string[] scenarios = result.GetValue(scenario) ?? [];
            if (scenarios.Length == 0 && preset is not null)
            {
                scenarios = [preset.Scenario];
            }

            if (scenarios.Length != 1)
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2001", "Exactly one --scenario is required in Phase 1.", "New here? Run `veyra quickstart`, or pick a preset from `veyra preset list`. `veyra scenario list` shows the scenarios.");
            }

            if ((result.GetValue(globals.Content) ?? []).Length > 0)
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2020", "--content cannot be used with generate in Phase 1: runs use the built-in veyra.core pack.", "Check a pack with `veyra content validate <path>`.");
            }

            string scenarioId = StripPack(scenarios[0]);
            if (!ScenarioIds.All.Contains(scenarioId))
            {
                return ctx.Fail(Cmd, ExitCodes.NotFound, "VY2002", "Unknown scenario: " + scenarios[0],
                    Closest.To(scenarioId, ScenarioIds.All) is { } near ? $"Did you mean --scenario {near}?" : "The scenarios are: " + string.Join(", ", ScenarioIds.All) + ".");
            }

            if (StripPack(result.GetValue(blueprint)!) != RunSpecification.BlueprintId)
            {
                return ctx.Fail(Cmd, ExitCodes.NotFound, "VY2003", "Unknown blueprint: " + result.GetValue(blueprint), "Phase 1 provides veyra.core/small-business.");
            }

            int employeeCount = Pick(result, employees, preset?.Employees);
            int dayCount = Pick(result, days, preset?.Days);
            int warmUpDays = Pick(result, warmUp, preset?.WarmUpDays);
            if (employeeCount is < 8 or > 60 || dayCount is < 1 or > 30 || warmUpDays is < 0 or > 14)
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2004", "Out-of-range window or size.", "employees 8-60, days 1-30, warm-up-days 0-14.");
            }

            if (!DateOnly.TryParseExact(result.GetValue(start), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly startDate))
            {
                return ctx.Fail(Cmd, ExitCodes.Usage, "VY2005", "--start must look like 2026-03-02.");
            }

            string profile = ExportProfiles.Native;
            List<string> formats = [];
            foreach (string item in OrPreset(result.GetValue(export), preset?.Exports))
            {
                string[] parts = item.Split(':', 2);
                if (parts.Length != 2 || !ExportProfiles.All.Contains(parts[0]) || !ExportFormatIds.All.Contains(parts[1]))
                {
                    return ctx.Fail(Cmd, ExitCodes.Usage, "VY2006", "Invalid --export value: " + item, "Use profile:format, for example native:evtx-xml. Profiles: native, enriched, instructor.");
                }

                if (formats.Count > 0 && parts[0] != profile)
                {
                    return ctx.Fail(Cmd, ExitCodes.Usage, "VY2007", "One profile per generation in Phase 1.");
                }

                profile = parts[0];
                if (parts[1] != ExportFormatIds.VcdJsonl && !formats.Contains(parts[1]))
                {
                    formats.Add(parts[1]);
                }
            }

            if (formats.Count == 0)
            {
                formats.AddRange(ExportFormatIds.Default);
            }

            string? postureId = PostureOf(result.GetValue(posture) is { Length: > 0 } givenPosture ? givenPosture : preset?.Posture);
            if (postureId is not null && !RunGenerator.SensorPostures(BuiltInContent.Model).Contains(postureId))
            {
                return ctx.Fail(Cmd, ExitCodes.NotFound, "VY2012", "Unknown sensor posture: " + postureId, "Available: " + string.Join(", ", RunGenerator.SensorPostures(BuiltInContent.Model)));
            }

            ulong seedValue = result.GetValue(seed) ?? preset?.Seed ?? RandomSeed();
            SimInstant windowStart = RunGenerator.HeadquartersTimeZone(BuiltInContent.Model).ToUtc(startDate, TimeOnly.MinValue);
            // Preset parameters belong to the preset's scenario; the last value given for a name wins.
            var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal);
            ImmutableArray<string> presetParameters = preset is not null && preset.Scenario == scenarioId ? preset.Parameters : [];
            foreach (string item in presetParameters.Concat(result.GetValue(param) ?? []))
            {
                int eq = item.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0)
                {
                    return ctx.Fail(Cmd, ExitCodes.Usage, "VY2013", "--param needs name=value: " + item);
                }

                string paramName = item[..eq];
                parameters[paramName[(paramName.LastIndexOf('.') + 1)..]] = item[(eq + 1)..];
            }

            var spec = new RunSpecification(seedValue, scenarioId, windowStart, dayCount, employeeCount, warmUpDays, postureId, [.. parameters.Select(p => new ScenarioFact(p.Key, p.Value))], result.GetValue(allowProjected))
            {
                NaturalDays = result.GetValue(naturalDays),
            };
            string runName = result.GetValue(name) is { Length: > 0 } n ? n : BuiltInContent.Catalog.Scenarios.First(s => s.Name == scenarioId).Title;
            var request = new GenerateRequest(spec, runName, profile, [.. formats], NewRunId(), DateTimeOffset.UtcNow, Version.Text);
            (string specDigest, string key) = RunService.Keys(request);

            if (result.GetValue(dryRun))
            {
                long estimate = (long)employeeCount * dayCount * 165L;
                return ctx.Ok(
                    Cmd,
                    j =>
                    {
                        j.WriteBoolean("dryRun", true);
                        j.WriteString("scenario", scenarioId);
                        j.WriteNumber("seed", seedValue);
                        j.WriteNumber("estimatedRecords", estimate);
                        j.WriteString("specDigest", specDigest);
                        j.WriteString("determinismKey", key);
                    },
                    () => ctx.Console.MarkupLine($"Plan: {Text.Escape(scenarioId)} · {employeeCount} employees · {dayCount} day(s) + {warmUpDays} warm-up · seed {seedValue} · about {estimate:N0} records (rough)"));
            }

            using var cts = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };
            Console.CancelKeyPress += handler;
            GeneratedRun run;
            // A run made earlier with the same request has the same folder, and is not ours to remove.
            bool existed = Directory.Exists(Path.Combine(ctx.RunsDirectory, RunService.FolderName(request)));
            try
            {
                ctx.Step($"Simulating {scenarioId} (seed {seedValue})...");
                run = RunService.Generate(request, new DirectoryRunLocation(ctx.RunsDirectory), cts.Token);
            }
            catch (OperationCanceledException)
            {
                if (!existed)
                {
                    DeletePartial(ctx, request);
                }

                return ctx.Fail(Cmd, ExitCodes.Cancelled, "VY1130", "Cancelled.");
            }
            catch (ScenarioPlanningException ex)
            {
                if (!existed)
                {
                    DeletePartial(ctx, request);
                }

                return ctx.Fail(Cmd, ex.Code is "VY3102" or "VY2101" ? ExitCodes.Usage : ExitCodes.ValidationFailed, ex.Code, ex.Message[(ex.Code.Length + 2)..]);
            }
            finally
            {
                Console.CancelKeyPress -= handler;
            }

            string directory = Path.Combine(ctx.RunsDirectory, run.FolderName);
            using (var catalog = RunCatalog.Open(ctx.CatalogPath))
            {
                catalog.Upsert(RunFolder.Read(directory));
            }

            List<string> bundles = [];
            foreach (string kind in OrPreset(result.GetValue(bundle), preset?.Bundles).Distinct())
            {
                if (!Enum.TryParse(kind, ignoreCase: true, out BundleKind bundleKind))
                {
                    return ctx.Fail(Cmd, ExitCodes.Usage, "VY2008", "Unknown bundle kind: " + kind, "Use learner or instructor.");
                }

                string zip = Path.Combine(ctx.RunsDirectory, run.FolderName + "-" + kind.ToLowerInvariant() + ".zip");
                BundleBuilder.Build(directory, zip, bundleKind);
                bundles.Add(zip);
            }

            int errors = run.Reports.Sum(r => r.Errors);
            int warnings = run.Reports.Sum(r => r.Warnings);
            ImmutableArray<CheckResult> failed = [.. run.Reports.SelectMany(r => r.Checks).Where(c => !c.Passed && c.Severity == "error")];
            int exit = errors > 0 ? ExitCodes.ValidationFailed : ExitCodes.Success;
            return ctx.Ok(
                Cmd,
                j =>
                {
                    j.WriteString("runId", run.RunId);
                    j.WriteString("folder", run.FolderName);
                    j.WriteString("path", directory);
                    j.WriteString("scenario", scenarioId);
                    j.WriteNumber("seed", seedValue);
                    j.WriteNumber("records", run.Canonical.TotalRecords);
                    j.WriteString("canonicalDigest", "sha256:" + run.Canonical.CanonicalDigest);
                    j.WriteString("determinismKey", run.DeterminismKey);
                    j.WriteNumber("elapsedSeconds", run.ElapsedSeconds);
                    j.WriteStartObject("validation");
                    j.WriteNumber("errors", errors);
                    j.WriteNumber("warnings", warnings);
                    j.WriteStartArray("failedChecks");
                    foreach (CheckResult c in failed)
                    {
                        j.WriteStringValue(c.Id + ": " + c.Description);
                    }

                    j.WriteEndArray();
                    j.WriteEndObject();
                    j.WriteStartArray("bundles");
                    foreach (string b in bundles)
                    {
                        j.WriteStringValue(b);
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    ctx.Console.MarkupLine($"{(errors == 0 ? "[green]✔[/]" : "[red]✖[/]")} {Text.Escape(run.FolderName)}");
                    ctx.Console.MarkupLine($"  records {run.Canonical.TotalRecords:N0} · {run.ElapsedSeconds:0.0} s · validation {errors} error(s), {warnings} warning(s)");
                    foreach (CheckResult c in failed)
                    {
                        CliContext.Line("  failed " + c.Id + ": " + c.Description + (c.Detail.Length > 0 ? " (" + c.Detail + ")" : string.Empty));
                    }

                    ctx.Console.MarkupLine($"  seed {seedValue} · canonical sha256:{run.Canonical.CanonicalDigest[..16]}…");
                    CliContext.Line("  " + directory);
                    foreach (string b in bundles)
                    {
                        CliContext.Line("  bundle " + b);
                    }

                    if (!ctx.Quiet)
                    {
                        CliContext.Line();
                        CliContext.Line("Next:");
                        CliContext.Line("  veyra study                 read the briefing and questions");
                        CliContext.Line("  veyra study --hints         show hints; --answers shows the solution");
                        CliContext.Line("  cd \"$(veyra runs path)\"     go to the run folder");
                    }
                },
                exit);
        });
        return command;
    }

    public static Command Validate(GlobalOptions globals)
    {
        var run = new Argument<string>("run") { Description = "Run id, prefix, folder path or `last`" };
        var command = new Command("validate", "Re-run validation checks on a run: integrity plus the stored reports");
        command.Arguments.Add(run);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("validate", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            ImmutableArray<string> problems = RunFolder.Verify(found.Value.Directory);
            (int errors, int warnings, List<(string Report, string Id, bool Passed, string Severity)> checks) = ReadReports(found.Value.Directory);
            bool ok = problems.IsEmpty && errors == 0;
            return ctx.Ok(
                "validate",
                j =>
                {
                    j.WriteString("runId", found.Value.Entry.RunId);
                    j.WriteBoolean("integrity", problems.IsEmpty);
                    j.WriteNumber("errors", errors);
                    j.WriteNumber("warnings", warnings);
                    j.WriteStartArray("problems");
                    foreach (string p in problems)
                    {
                        j.WriteStringValue(p);
                    }

                    j.WriteEndArray();
                    j.WriteStartArray("checks");
                    foreach ((string report, string id, bool passed, string severity) in checks)
                    {
                        j.WriteStartObject();
                        j.WriteString("report", report);
                        j.WriteString("id", id);
                        j.WriteBoolean("passed", passed);
                        j.WriteString("severity", severity);
                        j.WriteEndObject();
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    ctx.Console.MarkupLine($"{(problems.IsEmpty ? "[green]✔[/]" : "[red]✖[/]")} integrity: {(problems.IsEmpty ? "digests match" : string.Join("; ", problems.Select(Text.Escape)))}");
                    foreach (IGrouping<string, (string Report, string Id, bool Passed, string Severity)> group in checks.GroupBy(c => c.Report))
                    {
                        int failed = group.Count(c => !c.Passed && c.Severity == "error");
                        ctx.Console.MarkupLine($"{(failed == 0 ? "[green]✔[/]" : "[red]✖[/]")} {group.Key}: {group.Count()} checks, {failed} error(s)");
                    }
                },
                ok ? ExitCodes.Success : ExitCodes.ValidationFailed);
        });
        return command;
    }

    public static Command Export(GlobalOptions globals)
    {
        var run = new Argument<string>("run");
        var profile = new Option<string>("--profile") { Description = "native, enriched or instructor", DefaultValueFactory = _ => ExportProfiles.Native };
        var format = new Option<string[]>("--format") { Description = "Format id (repeatable)" };
        var output = new Option<string>("--out") { Description = "Output directory (default: <run>/export-<profile>)" };
        var command = new Command("export", "Export a run in other profiles and formats (read from its canonical dataset)");
        command.Arguments.Add(run);
        command.Options.Add(profile);
        command.Options.Add(format);
        command.Options.Add(output);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("export", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            string profileId = result.GetValue(profile)!;
            ImmutableArray<string> formats = [.. (result.GetValue(format) ?? []).Where(f => f != ExportFormatIds.VcdJsonl)];
            if (!ExportProfiles.All.Contains(profileId) || formats.Any(f => !ExportFormatIds.All.Contains(f)))
            {
                return ctx.Fail("export", ExitCodes.Usage, "VY2006", "Unknown profile or format.", "Profiles: native, enriched, instructor. Formats: " + string.Join(", ", ExportFormatIds.All));
            }

            if (formats.IsEmpty)
            {
                formats = ExportFormatIds.Default;
            }

            string target = result.GetValue(output) is { Length: > 0 } o ? Path.GetFullPath(o) : Path.Combine(found.Value.Directory, "export-" + profileId);
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                return ctx.Fail("export", ExitCodes.Usage, "VY2009", "The output directory is not empty: " + target);
            }

            Directory.CreateDirectory(target);
            RunSpecification spec = SpecReader.Read(found.Value.Directory);
            ImmutableArray<string> problems = RunFolder.Verify(found.Value.Directory);
            if (!problems.IsEmpty)
            {
                return ctx.Fail("export", ExitCodes.ValidationFailed, "VY3001", "The run failed its integrity check: " + string.Join("; ", problems.Take(3)), "Run `veyra runs verify`.");
            }

            ctx.Step("Exporting from the canonical dataset...");
            var options = new ExportOptions(profileId, formats, RunGenerator.HeadquartersTimeZone(BuiltInContent.Model), spec.WindowStart, spec.WindowStart + TimeSpan.FromDays(spec.Days), WriteProvenance: false, WriteCanonical: false);
            var writer = new RunOutputWriter(new DirectoryOutputStore(target), options);
            string runDirectory = found.Value.Directory;
            CanonicalReader.ExportTo(relative => File.OpenRead(Path.Combine(runDirectory, relative.Replace('/', Path.DirectorySeparatorChar))), writer);
            bool same = true;
            return ctx.Ok(
                "export",
                j =>
                {
                    j.WriteString("path", target);
                    j.WriteString("profile", profileId);
                    j.WriteBoolean("canonicalDigestMatches", same);
                    j.WriteNumber("records", writer.Manifest.TotalRecords);
                },
                () => ctx.Console.MarkupLine($"{(same ? "[green]✔[/]" : "[red]✖[/]")} exported {writer.Manifest.TotalRecords:N0} records to {Text.Escape(target)} (canonical digest {(same ? "matches" : "DIFFERS from")} the run)"),
                same ? ExitCodes.Success : ExitCodes.ValidationFailed);
        });
        return command;
    }

    public static Command Bundle(GlobalOptions globals)
    {
        var run = new Argument<string>("run");
        var kind = new Option<string>("--kind") { Description = "learner or instructor", DefaultValueFactory = _ => "learner" };
        kind.AcceptOnlyFromAmong("learner", "instructor");
        var output = new Option<string>("--out") { Description = "ZIP file to create (default: next to the run folder)" };
        var command = new Command("bundle", "Create a learner or instructor bundle");
        command.Arguments.Add(run);
        command.Options.Add(kind);
        command.Options.Add(output);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("bundle", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            BundleKind bundleKind = result.GetValue(kind) == "instructor" ? BundleKind.Instructor : BundleKind.Learner;
            string zip = result.GetValue(output) is { Length: > 0 } o ? Path.GetFullPath(o) : Path.Combine(Path.GetDirectoryName(found.Value.Directory)!, found.Value.Entry.Folder + "-" + bundleKind.ToString().ToLowerInvariant() + ".zip");
            int entries = BundleBuilder.Build(found.Value.Directory, zip, bundleKind);
            ImmutableArray<string> findings = bundleKind == BundleKind.Learner ? BundleBuilder.ScanLearnerBundle(zip, allowVeyraFields: HasEnrichedExports(found.Value.Directory)) : [];
            if (!findings.IsEmpty)
            {
                File.Delete(zip);
                return ctx.Fail("bundle", ExitCodes.Refused, "VY5001", "The learner bundle contains instructor material: " + string.Join("; ", findings.Take(5)));
            }

            return ctx.Ok(
                "bundle",
                j =>
                {
                    j.WriteString("path", zip);
                    j.WriteString("kind", bundleKind.ToString().ToLowerInvariant());
                    j.WriteNumber("entries", entries);
                },
                () => ctx.Console.MarkupLine($"[green]✔[/] {Text.Escape(zip)} ({entries} entries)"));
        });
        return command;
    }

    public static Command Runs(GlobalOptions globals)
    {
        var command = new Command("runs", "Manage runs");
        command.Subcommands.Add(RunsList(globals));
        command.Subcommands.Add(RunsShow(globals));
        command.Subcommands.Add(RunsPath(globals));
        command.Subcommands.Add(RunsVerify(globals));
        command.Subcommands.Add(RunsRegenerate(globals));
        command.Subcommands.Add(RunsDelete(globals));
        command.Subcommands.Add(RunsReindex(globals));
        command.Subcommands.Add(RunsTag(globals));
        return command;
    }

    private static string? PostureOf(string? text) => string.IsNullOrEmpty(text) ? null : text.Contains('/', StringComparison.Ordinal) ? text : "veyra.core/" + text;

    internal static string StripPack(string id) => id.StartsWith("veyra.core/", StringComparison.Ordinal) ? id["veyra.core/".Length..] : id;

    private static Command RunsList(GlobalOptions globals)
    {
        var scenario = new Option<string>("--scenario") { Description = "Only runs of this scenario" };
        var command = new Command("list", "List runs");
        command.Options.Add(scenario);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            using var catalog = RunCatalog.Open(ctx.CatalogPath);
            if (catalog.List().IsEmpty)
            {
                catalog.Reindex(ctx.RunsDirectory);
            }

            string? filter = result.GetValue(scenario) is { Length: > 0 } s ? StripPack(s) : null;
            ImmutableArray<RunEntry> runs = [.. catalog.List().Where(r => filter is null || r.Scenario == filter)];
            return ctx.Ok(
                "runs list",
                j =>
                {
                    j.WriteStartArray("runs");
                    foreach (RunEntry r in runs)
                    {
                        WriteRun(j, r);
                    }

                    j.WriteEndArray();
                },
                () =>
                {
                    if (runs.IsEmpty)
                    {
                        ctx.Console.WriteLine("No runs yet. Try: veyra quickstart");
                        return;
                    }

                    var table = new Table();
                    table.AddColumn("Run");
                    table.AddColumn("Scenario");
                    table.AddColumn("Window");
                    table.AddColumn("Records");
                    table.AddColumn("Validation");
                    foreach (RunEntry r in runs)
                    {
                        table.AddRow(Text.Escape(r.Folder), Text.Escape(r.Scenario), r.Days + " d", r.Records.ToString("N0", CultureInfo.InvariantCulture), r.Errors == 0 ? $"✔ {r.Errors} errors · {r.Warnings} warnings" : $"✖ {r.Errors} errors");
                    }

                    ctx.Console.Write(table);
                });
        });
        return command;
    }

    private static Command RunsShow(GlobalOptions globals)
    {
        var run = new Argument<string>("run");
        var command = new Command("show", "Run details");
        command.Arguments.Add(run);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("runs show", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            RunEntry r = found.Value.Entry;
            return ctx.Ok(
                "runs show",
                j =>
                {
                    j.WritePropertyName("run");
                    WriteRun(j, r);
                    j.WriteString("path", found.Value.Directory);
                },
                () =>
                {
                    ctx.Console.MarkupLine($"[bold]{Text.Escape(r.Name)}[/]  {Text.Escape(r.RunId)}");
                    ctx.Console.MarkupLine($"  scenario {Text.Escape(r.Scenario)} · seed {r.Seed} · {r.Days} day(s) · {r.Employees} employees");
                    ctx.Console.MarkupLine($"  records {r.Records:N0} · validation {r.Errors} error(s), {r.Warnings} warning(s)");
                    ctx.Console.MarkupLine($"  determinism key {Text.Escape(r.DeterminismKey)}");
                    CliContext.Line("  " + found.Value.Directory);
                });
        });
        return command;
    }

    private static Command RunsPath(GlobalOptions globals)
    {
        var run = new Argument<string>("run") { Description = "Run id, prefix, folder path or `last`", DefaultValueFactory = _ => "last" };
        var command = new Command("path", "Print only the folder of a run, for use in scripts");
        command.Arguments.Add(run);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            return found is null
                ? ctx.Fail("runs path", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run), "Make one with `veyra quickstart`.")
                : ctx.Ok("runs path", j => j.WriteString("path", found.Value.Directory), () => CliContext.Line(found.Value.Directory));
        });
        return command;
    }

    /// <summary>A value given on the command line wins over the preset, which wins over the built-in default.</summary>
    private static int Pick(ParseResult result, Option<int> option, int? preset)
        => preset is { } value && result.GetResult(option) is null or { Implicit: true } ? value : result.GetValue(option);

    private static IEnumerable<string> OrPreset(string[]? given, ImmutableArray<string>? preset) => given is { Length: > 0 } ? given : preset ?? [];

    private static Command RunsVerify(GlobalOptions globals)
    {
        var run = new Argument<string>("run");
        var command = new Command("verify", "Recompute digests and compare them with the manifest");
        command.Arguments.Add(run);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("runs verify", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            ImmutableArray<string> problems = RunFolder.Verify(found.Value.Directory);
            return ctx.Ok(
                "runs verify",
                j =>
                {
                    j.WriteBoolean("intact", problems.IsEmpty);
                    j.WriteStartArray("problems");
                    foreach (string p in problems)
                    {
                        j.WriteStringValue(p);
                    }

                    j.WriteEndArray();
                },
                () => ctx.Console.MarkupLine(problems.IsEmpty ? "[green]✔[/] every digest matches" : "[red]✖[/] " + string.Join("; ", problems.Select(Text.Escape))),
                problems.IsEmpty ? ExitCodes.Success : ExitCodes.ValidationFailed);
        });
        return command;
    }

    private static Command RunsRegenerate(GlobalOptions globals)
    {
        var run = new Argument<string>("run");
        var command = new Command("regenerate", "Generate again from the locked specification and compare");
        command.Arguments.Add(run);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("runs regenerate", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            using (FileStream lockStream = File.OpenRead(Path.Combine(found.Value.Directory, "content.lock.json")))
            {
                var locked = Veyra.Content.Locking.ContentLock.ReadFrom(lockStream);
                Veyra.Content.Catalog.ContentCatalog current = BuiltInContent.Catalog;
                foreach (Veyra.Content.Locking.ContentLockPack pack in locked.Packs)
                {
                    if (pack.Id != current.PackId || pack.Digest != current.Digest)
                    {
                        return ctx.Fail("runs regenerate", ExitCodes.ValidationFailed, "VY1412", $"The locked content {pack.Id} {pack.Version} ({pack.Digest[..19]}...) is not available; this build has {current.PackId} {current.Version} ({current.Digest[..19]}...).", "Regeneration never falls back to different content.");
                    }
                }
            }

            RunSpecification spec = SpecReader.Read(found.Value.Directory);
            var request = new GenerateRequest(spec, found.Value.Entry.Name + " (regenerated)", ExportProfiles.Native, ExportFormatIds.Default, NewRunId(), DateTimeOffset.UtcNow, Version.Text);
            ctx.Step("Regenerating...");
            GeneratedRun regenerated = RunService.Generate(request, new DirectoryRunLocation(ctx.RunsDirectory));
            string directory = Path.Combine(ctx.RunsDirectory, regenerated.FolderName);
            using (var catalog = RunCatalog.Open(ctx.CatalogPath))
            {
                catalog.Upsert(RunFolder.Read(directory));
            }

            bool same = "sha256:" + regenerated.Canonical.CanonicalDigest == found.Value.Entry.CanonicalDigest;
            return ctx.Ok(
                "runs regenerate",
                j =>
                {
                    j.WriteString("runId", regenerated.RunId);
                    j.WriteBoolean("canonicalDigestMatches", same);
                },
                () => ctx.Console.MarkupLine($"{(same ? "[green]✔[/]" : "[red]✖[/]")} {Text.Escape(regenerated.FolderName)} canonical digest {(same ? "matches" : "differs from")} the original (saved as a new run)"),
                same ? ExitCodes.Success : ExitCodes.ValidationFailed);
        });
        return command;
    }

    private static Command RunsDelete(GlobalOptions globals)
    {
        var runs = new Argument<string[]>("run") { Arity = ArgumentArity.OneOrMore };
        var command = new Command("delete", "Delete runs (confirmation required)");
        command.Arguments.Add(runs);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            List<(RunEntry Entry, string Directory)> targets = [];
            foreach (string text in result.GetValue(runs)!)
            {
                (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, text);
                if (found is null)
                {
                    return ctx.Fail("runs delete", ExitCodes.NotFound, "VY4001", "Run not found: " + text);
                }

                targets.Add(found.Value);
            }

            if (!ctx.Yes)
            {
                if (ctx.NoInput || Console.IsInputRedirected)
                {
                    return ctx.Fail("runs delete", ExitCodes.Usage, "VY2010", "Deleting runs needs confirmation.", "Pass --yes to confirm without a prompt.");
                }

                if (!ctx.Console.Confirm($"Delete {targets.Count} run folder(s) permanently?", false))
                {
                    return ctx.Ok("runs delete", j => j.WriteNumber("deleted", 0), () => ctx.Console.WriteLine("Nothing deleted."));
                }
            }

            using var catalog = RunCatalog.Open(ctx.CatalogPath);
            foreach ((RunEntry entry, string directory) in targets)
            {
                Directory.Delete(directory, recursive: true);
                catalog.Remove(entry.RunId);
            }

            return ctx.Ok("runs delete", j => j.WriteNumber("deleted", targets.Count), () => ctx.Console.MarkupLine($"[green]✔[/] deleted {targets.Count} run(s)"));
        });
        return command;
    }

    private static Command RunsReindex(GlobalOptions globals)
    {
        var command = new Command("reindex", "Rebuild the catalog from run folders");
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            using var catalog = RunCatalog.Open(ctx.CatalogPath);
            int count = catalog.Reindex(ctx.RunsDirectory);
            return ctx.Ok("runs reindex", j => j.WriteNumber("runs", count), () => ctx.Console.MarkupLine($"[green]✔[/] indexed {count} run(s)"));
        });
        return command;
    }

    private static Command RunsTag(GlobalOptions globals)
    {
        var run = new Argument<string>("run");
        var tags = new Argument<string[]>("tag") { Arity = ArgumentArity.OneOrMore };
        var remove = new Option<bool>("--remove") { Description = "Remove the tags instead" };
        var command = new Command("tag", "Add or remove tags");
        command.Arguments.Add(run);
        command.Arguments.Add(tags);
        command.Options.Add(remove);
        command.SetAction(result =>
        {
            CliContext ctx = globals.Context(result);
            (RunEntry Entry, string Directory)? found = RunLookup.Resolve(ctx, result.GetValue(run)!);
            if (found is null)
            {
                return ctx.Fail("runs tag", ExitCodes.NotFound, "VY4001", "Run not found: " + result.GetValue(run));
            }

            using var catalog = RunCatalog.Open(ctx.CatalogPath);
            foreach (string tag in result.GetValue(tags)!)
            {
                if (result.GetValue(remove))
                {
                    catalog.RemoveTag(found.Value.Entry.RunId, tag);
                }
                else
                {
                    catalog.AddTag(found.Value.Entry.RunId, tag);
                }
            }

            ImmutableArray<string> current = catalog.Tags(found.Value.Entry.RunId);
            return ctx.Ok(
                "runs tag",
                j =>
                {
                    j.WriteStartArray("tags");
                    foreach (string t in current)
                    {
                        j.WriteStringValue(t);
                    }

                    j.WriteEndArray();
                },
                () => ctx.Console.MarkupLine("tags: " + (current.IsEmpty ? "(none)" : string.Join(", ", current.Select(Text.Escape)))));
        });
        return command;
    }

    private static void WriteRun(Utf8JsonWriter j, RunEntry r)
    {
        j.WriteStartObject();
        j.WriteString("id", r.RunId);
        j.WriteString("name", r.Name);
        j.WriteString("folder", r.Folder);
        j.WriteString("blueprint", "veyra.core/" + RunSpecification.BlueprintId);
        j.WriteStartArray("scenarios");
        j.WriteStringValue("veyra.core/" + r.Scenario);
        j.WriteEndArray();
        j.WriteString("status", "Completed");
        j.WriteNumber("seed", r.Seed);
        j.WriteNumber("days", r.Days);
        j.WriteNumber("employees", r.Employees);
        j.WriteNumber("records", r.Records);
        j.WriteString("createdAt", r.CreatedAt);
        j.WriteString("canonicalDigest", r.CanonicalDigest);
        j.WriteString("determinismKey", r.DeterminismKey);
        j.WriteStartObject("validation");
        j.WriteNumber("errors", r.Errors);
        j.WriteNumber("warnings", r.Warnings);
        j.WriteEndObject();
        j.WriteEndObject();
    }

    private static (int Errors, int Warnings, List<(string Report, string Id, bool Passed, string Severity)> Checks) ReadReports(string directory)
    {
        int errors = 0;
        int warnings = 0;
        List<(string Report, string Id, bool Passed, string Severity)> checks = [];
        string validation = Path.Combine(directory, "validation");
        if (!Directory.Exists(validation))
        {
            return (0, 0, checks);
        }

        string[] files = Directory.GetFiles(validation, "*.json");
        Array.Sort(files, StringComparer.Ordinal);
        foreach (string file in files)
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            string report = document.RootElement.GetProperty("report").GetString()!;
            foreach (JsonElement c in document.RootElement.GetProperty("checks").EnumerateArray())
            {
                bool passed = c.GetProperty("passed").GetBoolean();
                string severity = c.GetProperty("severity").GetString()!;
                checks.Add((report, c.GetProperty("id").GetString()!, passed, severity));
                if (!passed && severity == "error")
                {
                    errors++;
                }
                else if (!passed)
                {
                    warnings++;
                }
            }
        }

        return (errors, warnings, checks);
    }

    private static bool HasEnrichedExports(string directory) => Directory.Exists(Path.Combine(directory, "exports", ExportProfiles.Enriched));

    private static void DeletePartial(CliContext ctx, GenerateRequest request)
    {
        string path = Path.Combine(ctx.RunsDirectory, RunService.FolderName(request));
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static ulong RandomSeed() => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));

    private static string NewRunId()
    {
        const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        byte[] random = RandomNumberGenerator.GetBytes(10);
        char[] text = new char[26];
        for (int i = 9; i >= 0; i--)
        {
            text[i] = Alphabet[(int)(ms & 31)];
            ms >>= 5;
        }

        UInt128 bits = 0;
        foreach (byte b in random)
        {
            bits = (bits << 8) | b;
        }

        for (int i = 25; i >= 10; i--)
        {
            text[i] = Alphabet[(int)(bits & 31)];
            bits >>= 5;
        }

        return new string(text);
    }
}

internal static class SpecReader
{
    private static ImmutableArray<ScenarioFact> ReadParameters(JsonElement scenario)
    {
        ImmutableArray<ScenarioFact>.Builder list = ImmutableArray.CreateBuilder<ScenarioFact>();
        if (scenario.TryGetProperty("parameters", out JsonElement parameters))
        {
            foreach (JsonProperty p in parameters.EnumerateObject())
            {
                list.Add(new ScenarioFact(p.Name, p.Value.GetString() ?? string.Empty));
            }
        }

        return list.ToImmutable();
    }

    public static RunSpecification Read(string runDirectory)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(runDirectory, "spec.json")));
        JsonElement root = document.RootElement;
        JsonElement window = root.GetProperty("window");
        string scenario = RunCommands.StripPack(root.GetProperty("scenarios")[0].GetProperty("id").GetString()!);
        return new RunSpecification(
            root.GetProperty("seed").GetUInt64(),
            scenario,
            SimInstant.Parse(window.GetProperty("start").GetString()!),
            window.GetProperty("days").GetInt32(),
            root.GetProperty("blueprint").GetProperty("parameters").GetProperty("employees").GetInt32(),
            window.GetProperty("warmUpDays").GetInt32(),
            root.TryGetProperty("sensorPosture", out JsonElement posture) ? posture.GetString() : null,
            ReadParameters(root.GetProperty("scenarios")[0]),
            root.TryGetProperty("allowProjectedVersions", out JsonElement projected) && projected.GetBoolean())
        {
            NaturalDays = root.TryGetProperty("naturalDays", out JsonElement natural) && natural.GetBoolean(),
        };
    }
}

internal static class Version
{
    public const string Text = "0.1.0-phase1";
}
