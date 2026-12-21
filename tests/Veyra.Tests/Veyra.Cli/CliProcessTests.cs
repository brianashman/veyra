using System;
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
        (int exit, string stdout, string stderr) = Run("generate", "-s", "rdp-password-spray", "--seed", "3", "--days", "2", "--employees", "10", "--warm-up-days", "1", "--bundle", "learner", "--output", "json");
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
        using Process process = Process.Start(info)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout, stderr);
    }
}
