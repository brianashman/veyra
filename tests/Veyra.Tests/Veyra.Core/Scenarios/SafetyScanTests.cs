using System;
using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Scenarios;

[Trait(TestTraits.Category, TestTraits.Categories.Safety)]
public sealed class SafetyScanTests
{
    private static readonly string[] _banned =
    [
        "Process.Start", "ProcessStartInfo", "HttpClient", "System.Net.Sockets", "TcpClient", "UdpClient", "Assembly.Load", "DllImport", "LibraryImport", "Marshal.GetDelegateForFunctionPointer", "CSharpScript",
    ];

    [Fact]
    public void Product_Code_Never_Starts_Processes_Opens_Sockets_Or_Loads_Code()
    {
        string root = FindRoot();
        List<string> hits = [];
        foreach (string project in new[] { "Veyra.Core", "Veyra.Exporters", "Veyra.Application", "Veyra.Infrastructure", "Veyra.Cli" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", project), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                foreach (string token in _banned)
                {
                    if (text.Contains(token, StringComparison.Ordinal))
                    {
                        hits.Add(Path.GetRelativePath(root, file) + ": " + token);
                    }
                }
            }
        }

        hits.Should().BeEmpty();
    }

    [Fact]
    public void Scenario_Source_Contains_No_Real_Tool_Names_Or_Payload_Text()
    {
        string root = FindRoot();
        string[] forbidden = ["mimikatz", "cobalt", "metasploit", "powershell -enc", "-EncodedCommand", "Invoke-Expression", "hydra", "crowbar"];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "Veyra.Core", "Scenarios"), "*.cs"))
        {
            string text = File.ReadAllText(file);
            foreach (string word in forbidden)
            {
                text.Contains(word, StringComparison.OrdinalIgnoreCase).Should().BeFalse(file + " contains " + word);
            }
        }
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
}
