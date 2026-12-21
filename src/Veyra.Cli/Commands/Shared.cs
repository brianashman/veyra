using System;
using System.CommandLine;
using System.IO;
using System.Linq;
using Veyra.Infrastructure.Runs;

namespace Veyra.Cli.Commands;

/// <summary>The global options (<c>--data-dir</c>, <c>--output</c>, ...).</summary>
internal sealed class GlobalOptions
{
    public GlobalOptions()
    {
        DataDir = new Option<string>("--data-dir") { Description = "Data directory (env VEYRA_DATA_DIR)", Recursive = true, DefaultValueFactory = _ => Environment.GetEnvironmentVariable("VEYRA_DATA_DIR") ?? DefaultDataDirectory() };
        Output = new Option<string>("--output") { Description = "Result format: text or json (env VEYRA_OUTPUT)", Recursive = true, DefaultValueFactory = _ => "text" };
        Output.AcceptOnlyFromAmong("text", "json");
        Progress = new Option<string>("--progress") { Description = "Progress on standard error: auto, plain, json, none", Recursive = true, DefaultValueFactory = _ => "auto" };
        Progress.AcceptOnlyFromAmong("auto", "plain", "json", "none");
        NoColor = new Option<bool>("--no-color") { Description = "Disable ANSI color (env NO_COLOR)", Recursive = true, DefaultValueFactory = _ => Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 } };
        NoInput = new Option<bool>("--no-input") { Description = "Never prompt (env VEYRA_NO_INPUT)", Recursive = true, DefaultValueFactory = _ => Environment.GetEnvironmentVariable("VEYRA_NO_INPUT") is { Length: > 0 } };
        Yes = new Option<bool>("--yes") { Description = "Confirm destructive actions without prompting", Recursive = true };
        Quiet = new Option<bool>("--quiet", "-q") { Description = "Less human output", Recursive = true };
        Verbose = new Option<bool>("--verbose", "-v") { Description = "More human output", Recursive = true };
        LogLevel = new Option<string>("--log-level") { Description = "Operational log level (env VEYRA_LOG_LEVEL)", Recursive = true, DefaultValueFactory = _ => Environment.GetEnvironmentVariable("VEYRA_LOG_LEVEL") ?? "information" };
        Content = new Option<string[]>("--content") { Description = "Extra content pack path (repeatable; Phase 1 uses it only with `content validate`)", Recursive = true };
    }

    public Option<string> DataDir { get; }

    public Option<string> Output { get; }

    public Option<string> Progress { get; }

    public Option<bool> NoColor { get; }

    public Option<bool> NoInput { get; }

    public Option<bool> Yes { get; }

    public Option<bool> Quiet { get; }

    public Option<bool> Verbose { get; }

    public Option<string> LogLevel { get; }

    public Option<string[]> Content { get; }

    public static string DefaultDataDirectory() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veyra");

    public void AddTo(RootCommand root)
    {
        root.Options.Add(DataDir);
        root.Options.Add(Output);
        root.Options.Add(Progress);
        root.Options.Add(NoColor);
        root.Options.Add(NoInput);
        root.Options.Add(Yes);
        root.Options.Add(Quiet);
        root.Options.Add(Verbose);
        root.Options.Add(LogLevel);
        root.Options.Add(Content);
    }

    public CliContext Context(ParseResult result)
    {
        string dataDirectory = Path.GetFullPath(result.GetValue(DataDir)!);
        return new CliContext(
            dataDirectory,
            Resolve(result, Output, "VEYRA_OUTPUT", "output", dataDirectory, "text") == "json",
            result.GetValue(NoColor),
            result.GetValue(NoInput),
            result.GetValue(Yes),
            Resolve(result, Progress, null, "progress", dataDirectory, "auto"),
            result.GetValue(Quiet));
    }

    /// <summary>Precedence of CLI §2: command-line option, then environment variable, then <c>settings.json</c>, then the built-in default.</summary>
    internal static string Resolve(ParseResult result, Option<string> option, string? environmentVariable, string settingName, string dataDirectory, string builtIn)
    {
        System.CommandLine.Parsing.OptionResult? given = result.GetResult(option);
        if (given is not null && !given.Implicit && result.GetValue(option) is { Length: > 0 } fromCommandLine)
        {
            return fromCommandLine;
        }

        if (environmentVariable is not null && Environment.GetEnvironmentVariable(environmentVariable) is { Length: > 0 } fromEnvironment)
        {
            return fromEnvironment;
        }

        string path = Path.Combine(dataDirectory, "settings.json");
        if (File.Exists(path))
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
                if (document.RootElement.TryGetProperty(settingName, out System.Text.Json.JsonElement value) && value.GetString() is { Length: > 0 } fromSettings)
                {
                    return fromSettings;
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // A damaged settings file is ignored here; `veyra doctor` reports it.
            }
        }

        return builtIn;
    }
}

internal static class RunLookup
{
    public static (RunEntry Entry, string Directory)? Resolve(CliContext context, string text)
    {
        if (Directory.Exists(text) && File.Exists(Path.Combine(text, "run.json")))
        {
            string full = Path.GetFullPath(text);
            return (RunFolder.Read(full), full);
        }

        using var catalog = RunCatalog.Open(context.CatalogPath);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            RunEntry? entry = text == "last" ? catalog.List().FirstOrDefault() : catalog.Find(text);
            if (entry is null)
            {
                catalog.Reindex(context.RunsDirectory);
                continue;
            }

            string directory = Path.Combine(context.RunsDirectory, entry.Folder);
            if (Directory.Exists(directory))
            {
                return (entry, directory);
            }

            catalog.Reindex(context.RunsDirectory);
        }

        return null;
    }
}
