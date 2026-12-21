using System.Collections.Generic;
using AwesomeAssertions;
using Veyra.Content;
using Veyra.Content.Reading;
using Veyra.Core.Validation;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class ContentPathValidatorTests
{
    [Theory]
    [InlineData("pack.yaml")]
    [InlineData("blueprints/small-business.yaml")]
    [InlineData("templates/email/vendor-invoice/01.mustache")]
    [InlineData("datasets/given-names.en-US.tsv")]
    [InlineData("datasets/given-names.en-US.dataset.yaml")]
    [InlineData("LICENSES/attack-terms-of-use.txt")]
    [InlineData("scenarios/rdp-spray/assets/note-1.txt")]
    public void ValidateFilePath_AcceptsValidPaths(string path)
    {
        List<Diagnostic> diagnostics = [];

        bool valid = ContentPathValidator.ValidateFilePath(path, diagnostics, "veyra.test");

        valid.Should().BeTrue();
        diagnostics.Should().BeEmpty();
    }

    [Theory]
    [InlineData("../secret.yaml")]
    [InlineData("blueprints/../pack.yaml")]
    [InlineData("./pack.yaml")]
    [InlineData("a/./b.yaml")]
    [InlineData("..")]
    [InlineData(".")]
    public void ValidateFilePath_RejectsTraversalSegments(string path)
    {
        List<Diagnostic> diagnostics = [];

        bool valid = ContentPathValidator.ValidateFilePath(path, diagnostics);

        valid.Should().BeFalse();
        diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.PathTraversal);
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("/pack.yaml")]
    [InlineData("C:/windows/win.ini")]
    [InlineData("c:pack.yaml")]
    public void ValidateFilePath_RejectsAbsolutePaths(string path)
    {
        List<Diagnostic> diagnostics = [];

        bool valid = ContentPathValidator.ValidateFilePath(path, diagnostics);

        valid.Should().BeFalse();
        diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.PathAbsolute);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con.yaml")]
    [InlineData("blueprints/PRN.txt")]
    [InlineData("aux")]
    [InlineData("NUL.yaml")]
    [InlineData("COM1")]
    [InlineData("com9.yaml")]
    [InlineData("LPT1.txt")]
    [InlineData("lpt9")]
    public void ValidateFilePath_RejectsWindowsDeviceNames(string path)
    {
        List<Diagnostic> diagnostics = [];

        bool valid = ContentPathValidator.ValidateFilePath(path, diagnostics);

        valid.Should().BeFalse();
        diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.PathDeviceName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("blueprints\\small.yaml")]
    [InlineData("blueprints/")]
    [InlineData("blueprints//small.yaml")]
    [InlineData("Blueprints/small.yaml")]
    [InlineData("blueprints/small_file.yaml")]
    [InlineData("blueprints/small file.yaml")]
    [InlineData("blueprints/small.yaml.")]
    [InlineData("blueprints/LICENSES/file.txt")]
    [InlineData("LICENSES")]
    [InlineData("bad\0name.yaml")]
    public void ValidateFilePath_RejectsInvalidCharactersAndFormat(string path)
    {
        List<Diagnostic> diagnostics = [];

        bool valid = ContentPathValidator.ValidateFilePath(path, diagnostics);

        valid.Should().BeFalse();
        diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.PathInvalid);
    }
}
