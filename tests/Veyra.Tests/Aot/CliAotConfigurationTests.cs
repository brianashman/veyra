using System;
using System.IO;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace Veyra.Tests.Aot;

public sealed class CliAotConfigurationTests
{
    [Fact]
    [Trait("Category", "Aot")]
    [Trait("Speed", "Fast")]
    public void DirectoryBuildProps_Enables_AotAndJsonSourceGenGuards()
    {
        string? directory = AppContext.BaseDirectory;
        string? propsPath = null;
        while (directory is not null)
        {
            string candidate = Path.Combine(directory, "Directory.Build.props");
            if (File.Exists(candidate))
            {
                propsPath = candidate;
                break;
            }

            directory = Path.GetDirectoryName(directory);
        }

        propsPath.Should().NotBeNull();
        var doc = XDocument.Load(propsPath!);
        string content = doc.ToString();

        content.Should().Contain("<IsAotCompatible>true</IsAotCompatible>");
        content.Should().Contain("<PublishAot>true</PublishAot>");
        content.Should().Contain("<TrimmerSingleWarn>false</TrimmerSingleWarn>");
        content.Should().Contain("<InvariantGlobalization>true</InvariantGlobalization>");
        content.Should().Contain("<JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>");
        content.Should().Contain("BannedSymbols.Content.txt");
    }
}
