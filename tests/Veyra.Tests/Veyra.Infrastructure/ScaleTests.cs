using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Veyra.Content;
using Veyra.Content.Catalog;
using Veyra.Core.Environment;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.World;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Infrastructure;

/// <summary>
/// EX-AT-07 and M03-AT-5. The full measurement (1,000 employees, 30 days) is run by <c>benchmarks/Veyra.Benchmarks</c>; its results are recorded in
/// PROGRESS.md. These tests keep the two properties it depends on from regressing in every pull request: memory does not grow with run length,
/// and a 1,000-employee world is generated quickly and consistently.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Slow)]
public sealed class ScaleTests
{
    // EX-AT-07 (proxy): exporting four times as many days does not raise the peak working set in proportion; it stays far below the 1.5 GB target.
    [Fact]
    public void Peak_Working_Set_Does_Not_Grow_With_The_Length_Of_The_Run()
    {
        JsonElement shortRun = Measure(employees: 30, days: 7);
        JsonElement longRun = Measure(employees: 30, days: 28);
        long shortMb = shortRun.GetProperty("peakWorkingSetMB").GetInt64();
        long longMb = longRun.GetProperty("peakWorkingSetMB").GetInt64();
        longRun.GetProperty("records").GetInt64().Should().BeGreaterThan(3 * shortRun.GetProperty("records").GetInt64());
        longRun.GetProperty("validationErrors").GetInt32().Should().Be(0);
        longMb.Should().BeLessThan(1536);
        longMb.Should().BeLessThan((long)(shortMb * 1.35) + 40, $"peak working set grew from {shortMb} MB to {longMb} MB while the run became four times longer");
    }

    // M03-AT-5 and the layout of a very large organization.
    [Fact]
    public void A_1000_Employee_World_Is_Generated_Quickly_And_Consistently()
    {
        ContentCatalog catalog = Raise(1000);
        var watch = Stopwatch.StartNew();
        WorldModel world = SmallBusinessGenerator.Generate(5, 1000, catalog.Model.Parts, RunSpecification.BlueprintContentId, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0));
        watch.Stop();
        watch.Elapsed.TotalSeconds.Should().BeLessThan(5);
        world.Accounts.Should().HaveCount(1000);
        world.Hosts.Count(h => h.Role == HostRole.Workstation).Should().Be(1000);
        world.Hosts.Select(h => h.IpAddress).Should().OnlyHaveUniqueItems();
        world.Hosts.Select(h => h.Name).Should().OnlyHaveUniqueItems();
        world.Accounts.Select(a => a.SamAccountName).Should().OnlyHaveUniqueItems();
        world.Accounts.Select(a => a.DisplayName).Should().OnlyHaveUniqueItems();
        world.Hosts.All(h => System.Net.IPAddress.TryParse(h.IpAddress, out System.Net.IPAddress? parsed) && parsed is not null && h.IpAddress.StartsWith("10.20.", StringComparison.Ordinal)).Should().BeTrue();
        world.Hosts.Where(h => h.Role == HostRole.Workstation).Select(h => h.IpAddress).Should().NotContain(a => a.StartsWith("10.20.20.", StringComparison.Ordinal), "the mobile network is 10.20.20.0/24");
    }

    private static JsonElement Measure(int employees, int days)
    {
        string root = FindRoot();
        string configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Debug" : "Release";
        string harness = Path.Combine(root, "benchmarks", "Veyra.Benchmarks", "bin", configuration, "net10.0", "Veyra.Benchmarks.dll");
        File.Exists(harness).Should().BeTrue("the solution must be built before the scale tests run: " + harness);
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in new[] { harness, "scale", "--employees", employees.ToString(CultureInfo.InvariantCulture), "--days", days.ToString(CultureInfo.InvariantCulture), "--formats", "evtx-xml" })
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using Process process = Process.Start(info)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, stderr + stdout);
        return JsonDocument.Parse(stdout.Trim().Split('\n')[^1]).RootElement.Clone();
    }

    private static ContentCatalog Raise(int employees)
    {
        var source = new EmbeddedContentSource();
        var pack = new MemoryPack();
        foreach (ContentFileInfo file in source.ListFiles())
        {
            using Stream stream = source.OpenRead(file.RelativePath);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            byte[] bytes = memory.ToArray();
            if (file.RelativePath == "blueprints/small-business.yaml")
            {
                bytes = new UTF8Encoding(false).GetBytes(Encoding.UTF8.GetString(bytes).Replace("max: 60 }", "max: " + employees.ToString(CultureInfo.InvariantCulture) + " }", StringComparison.Ordinal));
            }

            pack.Files[file.RelativePath] = bytes;
        }

        ContentLoadResult result = ContentLoader.Load(pack, "test");
        return result.Catalog ?? throw new InvalidOperationException(string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
    }

    private static string FindRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Veyra.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class MemoryPack : IContentSource
    {
        public SortedDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public string DisplayName => "memory";

        public IReadOnlyList<ContentFileInfo> ListFiles() => [.. Files.Select(f => new ContentFileInfo(f.Key, f.Value.Length))];

        public Stream OpenRead(string relativePath) => new MemoryStream(Files[relativePath]);
    }
}
