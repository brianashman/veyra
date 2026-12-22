using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AwesomeAssertions;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Cli;

[Trait(TestTraits.Category, TestTraits.Categories.Cli)]
public sealed class CliProcessTests : IDisposable
{
    private Dictionary<string, string>? _environment;

    private readonly string _data = Path.Combine(Path.GetTempPath(), "veyra-cli-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public void Version_Writes_Exactly_One_Json_Document_On_Stdout()
    {
        (int exit, string stdout, _) = Run("version", "--output", "json");
        exit.Should().Be(0);
        using var document = JsonDocument.Parse(stdout);
        document.RootElement.GetProperty("schema").GetString().Should().Be("veyra.cli/1");
        document.RootElement.GetProperty("command").GetString().Should().Be("version");
        document.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void Missing_Scenario_Is_A_Usage_Error_And_Unknown_Scenario_Is_Not_Found()
    {
        Run("generate", "--no-input").ExitCode.Should().Be(2);
        Run("generate", "-s", "nope", "--output", "json").ExitCode.Should().Be(4);
        Run("runs", "show", "doesnotexist").ExitCode.Should().Be(4);
    }

    [Fact]
    public void Generate_Validate_Bundle_List_And_Delete_Work_End_To_End()
    {
        (int exit, string stdout, string stderr) = Run("generate", "-s", "rdp-password-spray", "--seed", "3", "--days", "7", "--employees", "10", "--warm-up-days", "1", "--bundle", "learner", "--output", "json");
        exit.Should().Be(0, stderr);
        using (var generated = JsonDocument.Parse(stdout))
        {
            generated.RootElement.GetProperty("data").GetProperty("validation").GetProperty("errors").GetInt32().Should().Be(0);
        }

        Run("validate", "last").ExitCode.Should().Be(0);
        Run("runs", "verify", "last").ExitCode.Should().Be(0);
        (_, string list, _) = Run("runs", "list", "--output", "json");
        using (var listed = JsonDocument.Parse(list))
        {
            listed.RootElement.GetProperty("data").GetProperty("runs").GetArrayLength().Should().Be(1);
        }

        Run("runs", "delete", "last", "--no-input").ExitCode.Should().Be(2);
        Run("runs", "delete", "last", "--yes").ExitCode.Should().Be(0);
    }

    [Fact]
    public void Every_Phase1_Command_Family_Exists()
    {
        foreach (string[] args in new[]
        {
            new[] { "runs", "list" }, new[] { "scenario", "list" }, new[] { "blueprint", "list" }, new[] { "content", "list" }, new[] { "settings", "list" }, new[] { "doctor" }, new[] { "completion", "bash" },
        })
        {
            List<string> all = [.. args, "--output", "json"];
            if (args[0] == "completion")
            {
                all.RemoveRange(all.Count - 2, 2);
            }

            Run([.. all]).ExitCode.Should().Be(0, string.Join(' ', args));
        }
    }


    [Fact]
    public void Content_Explain_Pack_And_Schema_Export_Work()
    {
        Run("content", "explain", "VY1220").ExitCode.Should().Be(0);
        Run("content", "explain", "vy9999").ExitCode.Should().Be(4);

        string folder = Path.Combine(_data, "pack-source");
        CopyBuiltInPack(folder);
        string archive = Path.Combine(_data, "veyra.core.veyrapack");
        (int exit, string stdout, string stderr) = Run("content", "pack", folder, "--out", archive, "--output", "json");
        exit.Should().Be(0, stderr + stdout);
        using (var packed = JsonDocument.Parse(stdout))
        {
            // CP-AT-02 through the CLI: the archive of the folder has the digest of the built-in pack.
            string digest = packed.RootElement.GetProperty("data").GetProperty("digest").GetString()!;
            (int validated, string validateOut, _) = Run("content", "validate", archive, "--output", "json");
            validated.Should().Be(0);
            using var validation = JsonDocument.Parse(validateOut);
            validation.RootElement.GetProperty("data").GetProperty("digest").GetString().Should().Be(digest);
            (_, string builtInOut, _) = Run("content", "validate", "--output", "json");
            using var builtIn = JsonDocument.Parse(builtInOut);
            builtIn.RootElement.GetProperty("data").GetProperty("digest").GetString().Should().Be(digest);
        }

        Run("content", "pack", folder, "--out", archive).ExitCode.Should().Be(2);
        string schemas = Path.Combine(_data, "schemas");
        Run("content", "schema", "export", "--out", schemas).ExitCode.Should().Be(0);
        Directory.GetFiles(schemas, "*.json").Should().HaveCount(18);
        Run("content", "schema", "export", "--cli", "--out", schemas).ExitCode.Should().Be(0);
        File.Exists(Path.Combine(schemas, "cli-envelope.json")).Should().BeTrue();
        Run("generate", "-s", "rdp-password-spray", "--content", folder).ExitCode.Should().Be(2);
    }

    // M06-AT-3: the JSON output of commands validates against the published veyra.cli/1 schema.
    [Fact]
    public void Json_Output_Validates_Against_The_Published_Cli_Schema()
    {
        string schemaFolder = Path.Combine(_data, "schemas");
        Run("content", "schema", "export", "--cli", "--out", schemaFolder).ExitCode.Should().Be(0);
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(schemaFolder, "cli-envelope.json")));
        string[][] commands =
        [
            ["version"], ["doctor"], ["scenario", "list"], ["scenario", "show", "rdp-password-spray"], ["blueprint", "list"], ["content", "list"], ["content", "validate"], ["content", "explain", "VY1501"],
            ["settings", "list"], ["runs", "list"], ["generate", "-s", "admin-discovery-troubleshooting", "--seed", "4", "--employees", "8", "--days", "5", "--warm-up-days", "1"], ["runs", "list"], ["validate", "last"], ["runs", "show", "last"],
            ["generate", "-s", "nope"], ["runs", "show", "missing"],
        ];
        foreach (string[] command in commands)
        {
            (_, string stdout, _) = Run([.. command, "--output", "json"]);
            using var document = JsonDocument.Parse(stdout);
            AssertMatches(schema.RootElement, document.RootElement, string.Join(' ', command));
        }
    }

    private static void AssertMatches(JsonElement schema, JsonElement value, string where)
    {
        if (schema.TryGetProperty("const", out JsonElement constant))
        {
            value.ToString().Should().Be(constant.ToString(), where);
        }

        if (schema.TryGetProperty("enum", out JsonElement options))
        {
            options.EnumerateArray().Select(o => o.GetString()).Should().Contain(value.GetString(), where);
        }

        if (schema.TryGetProperty("type", out JsonElement type))
        {
            JsonValueKind expected = type.GetString() switch
            {
                "object" => JsonValueKind.Object,
                "array" => JsonValueKind.Array,
                "string" => JsonValueKind.String,
                "boolean" => value.ValueKind == JsonValueKind.False ? JsonValueKind.False : JsonValueKind.True,
                _ => value.ValueKind,
            };
            value.ValueKind.Should().Be(expected, where);
        }

        if (schema.TryGetProperty("pattern", out JsonElement pattern))
        {
            System.Text.RegularExpressions.Regex.IsMatch(value.GetString()!, pattern.GetString()!).Should().BeTrue(where + ": " + value.GetString());
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out JsonElement required))
            {
                foreach (JsonElement name in required.EnumerateArray())
                {
                    value.TryGetProperty(name.GetString()!, out _).Should().BeTrue(where + ": missing " + name.GetString());
                }
            }

            if (schema.TryGetProperty("properties", out JsonElement properties))
            {
                foreach (JsonProperty property in properties.EnumerateObject())
                {
                    if (value.TryGetProperty(property.Name, out JsonElement member))
                    {
                        AssertMatches(property.Value, member, where + "." + property.Name);
                    }
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            foreach (JsonElement item in value.EnumerateArray())
            {
                AssertMatches(items, item, where + "[]");
            }
        }
    }

    private static void CopyBuiltInPack(string destination)
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Veyra.slnx")))
        {
            root = Path.GetDirectoryName(root);
        }

        string source = Path.Combine(root!, "content", "packs", "veyra.core");
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }


    // CLI-AT-4: content-derived strings that contain markup characters render literally.
    [Fact]
    public void Markup_Characters_In_Content_Derived_Strings_Render_Literally()
    {
        Run("generate", "-s", "admin-discovery-troubleshooting", "--seed", "4", "--employees", "8", "--days", "5", "--warm-up-days", "1", "--name", "[red]Boom[/] [bold]x[/]").ExitCode.Should().Be(0);
        (int exit, string stdout, _) = Run("runs", "show", "last");
        exit.Should().Be(0);
        stdout.Should().Contain("[red]Boom[/]");
    }

    // CLI-AT-5: command-line option > environment variable > settings.json > built-in default.
    [Fact]
    public void Options_Environment_Settings_And_Defaults_Have_The_Documented_Precedence()
    {
        Dictionary<string, string> env = new() { ["VEYRA_OUTPUT"] = "json" };
        Run("version").Stdout.TrimStart().Should().StartWith("veyra");
        RunWith(env, "version").Stdout.TrimStart().Should().StartWith("{");
        RunWith(env, "version", "--output", "text").Stdout.TrimStart().Should().StartWith("veyra");

        Run("settings", "set", "output", "json").ExitCode.Should().Be(0);
        Run("version").Stdout.TrimStart().Should().StartWith("{", "settings.json beats the built-in default");
        RunWith(new Dictionary<string, string> { ["VEYRA_OUTPUT"] = "text" }, "version").Stdout.TrimStart().Should().StartWith("veyra", "the environment beats settings.json");
        Run("version", "--output", "text").Stdout.TrimStart().Should().StartWith("veyra", "the option beats settings.json");
    }

    [Fact]
    public void Every_Built_In_Preset_Plans_And_Explicit_Options_Override_It()
    {
        (int exit, string stdout, _) = Run("preset", "list", "--output", "json");
        exit.Should().Be(0);
        using var list = JsonDocument.Parse(stdout);
        string[] names = [.. list.RootElement.GetProperty("data").GetProperty("presets").EnumerateArray().Select(p => p.GetProperty("name").GetString()!)];
        names.Should().Equal("minimal", "password-spray", "account-lockouts", "handout-bundles", "siem-json", "low-visibility", "max-size");
        foreach (string name in names)
        {
            Run("generate", "--preset", name, "--dry-run").ExitCode.Should().Be(0, name);
        }

        Run("generate", "--preset", "password-spray", "--employees", "9", "--dry-run").Stdout.Should().Contain("9 employees").And.Contain("7 day(s) + 1 warm-up");
        Run("generate", "--preset", "nope", "--dry-run").ExitCode.Should().Be(4);
    }

    [Fact]
    public void A_Saved_Preset_With_Its_Seed_Reproduces_The_Run()
    {
        string first = Digest(Run("generate", "--preset", "minimal", "--employees", "9", "--seed", "6", "--output", "json").Stdout);
        Run("preset", "save", "minimal").ExitCode.Should().Be(2, "built-in names are reserved");
        Run("preset", "save", "Bad Name").ExitCode.Should().Be(2);
        Run("preset", "save", "mine", "--keep-seed").ExitCode.Should().Be(0);
        Run("preset", "save", "mine").ExitCode.Should().Be(2, "replacing needs --yes");
        Digest(Run("generate", "--preset", "mine", "--output", "json").Stdout).Should().Be(first);
        Run("preset", "delete", "minimal").ExitCode.Should().Be(2);
        // Files written before the field was renamed still load.
        string file = Path.Combine(_data, "presets.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"purpose\"", "\"audience\"", StringComparison.Ordinal));
        Run("preset", "show", "mine").ExitCode.Should().Be(0);
        Run("preset", "delete", "mine").ExitCode.Should().Be(0);
        Run("preset", "show", "mine").ExitCode.Should().Be(4);

        File.WriteAllText(Path.Combine(_data, "presets.json"), "{bad");
        Run("preset", "list").ExitCode.Should().Be(1);

        static string Digest(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("data").GetProperty("canonicalDigest").GetString()!;
        }
    }

    [Fact]
    public void Quickstart_Then_Study_Hides_Hints_And_Answers_Until_Asked()
    {
        Run("study").ExitCode.Should().Be(4);
        (int exit, string stdout, string stderr) = Run("quickstart", "account-lockouts");
        exit.Should().Be(0, stderr);
        stdout.Should().Contain("veyra study");
        Directory.Exists(Run("runs", "path").Stdout.Trim()).Should().BeTrue();

        Run("study").Stdout.Should().Contain("## Questions").And.NotContain("answer: ").And.NotContain("hint: ");
        Run("study", "--output", "json").Stdout.Should().NotContain("\"hints\"").And.NotContain("\"answer\"").And.NotContain("\"explanation\"");
        Run("study", "--hints").Stdout.Should().Contain("hint: ").And.NotContain("answer: ");
        Run("study", "--answers").Stdout.Should().Contain("answer: ");
    }

    // M06-AT-4: exit codes for success, usage errors, validation failure and not found.
    [Fact]
    public void Exit_Codes_Match_The_Specification()
    {
        Run("version").ExitCode.Should().Be(0);
        Run("generate", "--no-input").ExitCode.Should().Be(2);
        Run("runs", "show", "nothing").ExitCode.Should().Be(4);
        Run("scenario", "show", "nothing").ExitCode.Should().Be(4);
        string broken = Path.Combine(_data, "broken-pack");
        CopyBuiltInPack(broken);
        File.Delete(Path.Combine(broken, "datasets", "surnames.en-US.tsv"));
        Run("content", "validate", broken).ExitCode.Should().Be(3);
    }


    private (int ExitCode, string Stdout, string Stderr) RunWith(Dictionary<string, string> environment, params string[] args)
    {
        _environment = environment;
        try
        {
            return Run(args);
        }
        finally
        {
            _environment = null;
        }
    }

    private (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        string assembly = Path.Combine(AppContext.BaseDirectory, "veyra.dll");
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add(assembly);
        info.ArgumentList.Add("--data-dir");
        info.ArgumentList.Add(_data);
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        foreach (KeyValuePair<string, string> pair in _environment ?? [])
        {
            info.Environment[pair.Key] = pair.Value;
        }
        using Process process = Process.Start(info)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout, stderr);
    }
}
