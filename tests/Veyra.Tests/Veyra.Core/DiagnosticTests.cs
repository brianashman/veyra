using AwesomeAssertions;
using Veyra.Core.Validation;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class DiagnosticTests
{
    [Fact]
    public void Diagnostic_Factories_And_Equality_Work()
    {
        DiagnosticLocation location = new("veyra.core", "scenarios/sample/scenario.yaml", 12, 9, "veyra.core/sample");
        var error = Diagnostic.Error("VY1001", "Anchors are forbidden.", location, "Inline the value.");
        var warning = Diagnostic.Warning("VY1002", "Unused field.");
        var info = Diagnostic.Info("VY1003", "Pack loaded.");

        error.Severity.Should().Be(DiagnosticSeverity.Error);
        error.Location.Should().Be(location);
        error.Hint.Should().Be("Inline the value.");
        error.ToString().Should().Be("error VY1001 at veyra.core:scenarios/sample/scenario.yaml(12,9) [veyra.core/sample]: Anchors are forbidden.");

        warning.Severity.Should().Be(DiagnosticSeverity.Warning);
        warning.ToString().Should().Be("warning VY1002: Unused field.");

        info.Severity.Should().Be(DiagnosticSeverity.Info);
        info.ToString().Should().Be("info VY1003: Pack loaded.");
    }

    [Fact]
    public void DiagnosticLocation_Formats_Partial_Fields_Cleanly()
    {
        new DiagnosticLocation(Line: 7, Column: 3).ToString().Should().Be("7,3");
        new DiagnosticLocation(Line: 7).ToString().Should().Be("7");
        new DiagnosticLocation(ContentId: "veyra.core/small-business").ToString().Should().Be("veyra.core/small-business");
        new DiagnosticLocation(File: "pack.yaml", Line: 4).ToString().Should().Be("pack.yaml(4)");
        default(DiagnosticLocation).ToString().Should().BeEmpty();
    }
}
