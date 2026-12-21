using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Content;
using Veyra.Content.Catalog;
using Veyra.Core.Definitions;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Validation;
using Veyra.Infrastructure.Runs;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

/// <summary>Scenario DSL acceptance tests SD-AT-01 to SD-AT-07.</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
public sealed class ScenarioDslTests : IDisposable
{
    private const string Spray = "scenarios/rdp-password-spray/scenario.yaml";
    private const string Answers = "scenarios/rdp-password-spray/answer-key.yaml";
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "veyra-sd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    // SD-AT-01: every built-in scenario parses and validates with zero diagnostics (round trip is in ContentKindTests).
    [Fact]
    public void Built_In_Scenarios_Validate_With_Zero_Diagnostics()
    {
        ContentLoadResult result = BuiltInContent.Validate();
        result.Diagnostics.Should().BeEmpty();
        BuiltInContent.Model.Parts.Scenarios.Keys.Should().BeEquivalentTo("veyra.core/rdp-password-spray", "veyra.core/stale-mobile-lockouts", "veyra.core/admin-discovery-troubleshooting");
        foreach (ScenarioDefinition scenario in BuiltInContent.Model.Parts.Scenarios.Values)
        {
            scenario.Questions.Should().NotBeNull();
            scenario.AnswerKey.Should().NotBeNull();
            scenario.Expectations.Should().NotBeEmpty();
            scenario.Detections.Should().NotBeEmpty();
            scenario.Tests.Should().NotBeEmpty();
            scenario.Steps.Should().OnlyContain(s => ActivityCatalog.Find(s.Activity) != null);
        }
    }

    // SD-AT-02: each diagnostic of scenario DSL §10 has a fixture that triggers it, with the file (and a line where the node has one).
    [Theory]
    [InlineData("VY1201", Spray, "activity: adversary.remote-session.rdp", "activity: adversary.nonexistent", true)]
    [InlineData("VY1202", Spray, "passwordsPerRound: 1", "bogusParameter: 1", true)]
    [InlineData("VY1202", Spray, "        nights: \"param:nights\"\n", "", true)]
    [InlineData("VY1210", Spray, "users: \"binding:sprayList\"", "users: \"binding:nobody\"", true)]
    [InlineData("VY1210", Spray, "nights: \"param:nights\"", "nights: \"param:nosuchparam\"", true)]
    [InlineData("VY1211", Spray, "      where:\n        kind: User\n        enabled: true\n        administrator: false\n        owner: { exists: true }\n        password:", "      where:\n        kind: User\n        shoeSize: 9\n        enabled: true\n        administrator: false\n        owner: { exists: true }\n        password:", true)]
    [InlineData("VY1220", Spray, "attack: [T1110.003]", "attack: [T9999]", true)]
    [InlineData("VY1230", Spray, "at: { day: 1, local: { between: [\"19:30\", \"21:30\"] } }", "at: { after: \"step:discovery\" }", true)]
    [InlineData("VY1230", Spray, "exhausted: { goto: end }", "exhausted: { goto: nowhere }", true)]
    [InlineData("VY1240", Spray, "      source: windows.security\n      host: { role: DomainController }\n      match: { eventId: 4776 }", "      source: windows.system\n      host: { role: DomainController }\n      match: { eventId: 4776 }", true)]
    [InlineData("VY1250", Answers, "    attackerAddress: { value: \"{{ bindings.attacker.address }}\" }\n", "", false)]
    [InlineData("VY1260", Spray, "benignTwin: veyra.core/stale-mobile-lockouts", "benignTwin: veyra.core/nope", false)]
    [InlineData("VY1270", Answers, "{{ bindings.attacker.address }}", "{{ bindings.ghost.address }}", false)]
    [InlineData("VY1270", Spray, "sourceAddress: \"{{ bindings.attacker.address }}\"", "sourceAddress: \"{{ bindings.ghost.address }}\"", true)]
    public void Each_Scenario_Diagnostic_Has_A_Triggering_Fixture(string code, string file, string find, string replace, bool hasLine)
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Replace(file, find, replace);
        ContentLoadResult result = ContentLoader.Load(pack, "cli");
        result.Catalog.Should().BeNull();
        Diagnostic hit = result.Diagnostics.FirstOrDefault(d => d.Code == code)!;
        hit.Should().NotBeNull(string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
        hit.Location!.Value.File.Should().NotBeNull();
        if (hasLine)
        {
            hit.Location.Value.Line.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void A_Revoked_Technique_Is_Rejected_With_VY1221()
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Replace("catalogs/attack-enterprise.yaml", "{ id: T1110.003, name: Password Spraying, tactics: [credential-access] }", "{ id: T1110.003, name: Password Spraying, tactics: [credential-access], revoked: true }");
        ContentLoadResult result = ContentLoader.Load(pack, "cli");
        result.Diagnostics.Should().Contain(d => d.Code == "VY1221");
    }

    [Fact]
    public void A_Scenario_That_Needs_Missing_Questions_Or_Answers_Is_Rejected()
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Remove("scenarios/rdp-password-spray/questions.yaml");
        ContentLoader.Load(pack, "cli").Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.ReferenceNotFound);
    }

    // SD-AT-03: every case of every scenario's test matrix passes (expectations met or not observable; detections hit as declared).
    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.StaleMobileLockouts)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    public void Scenario_Test_Matrix_Passes(string scenario)
    {
        System.Collections.Immutable.ImmutableArray<ScenarioTestResult> results = ScenarioTester.Run(scenario, cancellation: TestContext.Current.CancellationToken);
        results.Should().NotBeEmpty();
        foreach (ScenarioTestResult result in results)
        {
            result.Rejected.Should().BeNull($"seed {result.Case.Seed} {result.Case.Posture}");
            result.Failures.Should().BeEmpty($"seed {result.Case.Seed} {result.Case.Posture}");
        }
    }

    [Fact]
    public void The_Windows_Default_Posture_Reports_Process_Expectations_As_Not_Observable()
    {
        ScenarioTestResult result = ScenarioTester.RunCase(ScenarioIds.RdpPasswordSpray, new ScenarioTestCase("veyra.core/small-business", 101, 7, "veyra.core/windows-default"), TestContext.Current.CancellationToken);
        result.Passed.Should().BeTrue(string.Join("; ", result.Failures));
        result.NotObservable.Should().Contain("e-discovery-processes");
    }

    [Fact]
    public void A_Posture_That_Cannot_Observe_A_Required_Expectation_Is_Rejected()
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Replace("sensors/posture-windows-default.yaml", "    - role: Firewall\n      profiles:\n        - veyra.core/pfsense-filterlog\n", "    - role: Firewall\n      profiles: []\n");
        ContentLoadResult result = ContentLoader.Load(pack, "cli");
        result.Catalog.Should().NotBeNull(string.Join("; ", result.Diagnostics.Select(d => d.ToString())));
        var output = new RecordingOutput();
        Action act = () => RunGenerator.Generate(new RunSpecification(1, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 12, 1, "veyra.core/windows-default"), result.Catalog!.Model, output);
        act.Should().Throw<ScenarioPlanningException>().Which.Code.Should().Be("VY3104");
    }

    // SD-AT-04: the resolved answer key references existing records, and every question resolves to an answer.
    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.StaleMobileLockouts)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    public void Answer_Keys_Resolve_Every_Question_To_Existing_Records(string scenario)
    {
        var output = new RecordingOutput();
        RunSummary summary = RunGenerator.Generate(new RunSpecification(7, scenario, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 15, 1), BuiltInContent.Model, output, TestContext.Current.CancellationToken);
        HashSet<string> recordIds = [.. output.All.Select(r => r.Record.Id.ToString())];
        summary.Scenario.Questions.Should().NotBeEmpty();
        foreach (QuestionReport question in summary.Scenario.Questions)
        {
            ResolvedAnswer? answer = summary.Scenario.Answers.FirstOrDefault(a => a.Ref == question.Ref);
            answer.Should().NotBeNull(question.Id);
            answer!.Value.Should().NotBeNullOrWhiteSpace(question.Id);
            answer.Value.Should().NotContain("{{");
            foreach (string record in answer.Records)
            {
                recordIds.Should().Contain(record, question.Id);
            }
        }

        summary.Scenario.Answers.Where(a => a.Type == "recordSelection").Should().OnlyContain(a => a.Records.Length == 1);
    }

    // SD-AT-05: bindings and step timing are identical for identical inputs, and change when only the seed changes.
    [Fact]
    public void Binding_Selection_And_Step_Timing_Are_Deterministic_And_Seed_Dependent()
    {
        static ScenarioReport Report(ulong seed)
        {
            var output = new RecordingOutput();
            return RunGenerator.Generate(new RunSpecification(seed, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 15, 1), BuiltInContent.Model, output, TestContext.Current.CancellationToken).Scenario;
        }

        ScenarioReport a = Report(10);
        ScenarioReport b = Report(10);
        ScenarioReport c = Report(11);
        a.Facts.Should().Equal(b.Facts);
        a.Steps.Select(s => (s.Id, s.Start, s.End, s.Outcome)).Should().Equal(b.Steps.Select(s => (s.Id, s.Start, s.End, s.Outcome)));
        a.Steps.Select(s => s.Start).Should().NotEqual(c.Steps.Select(s => s.Start));
    }

    [Fact]
    public void Scenario_Parameters_Change_The_Run_And_Out_Of_Range_Values_Are_Rejected()
    {
        ScenarioReport Report(params (string, string)[] parameters)
        {
            var output = new RecordingOutput();
            var spec = new RunSpecification(5, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 15, 1, null, [.. parameters.Select(p => new ScenarioFact(p.Item1, p.Item2))]);
            return RunGenerator.Generate(spec, BuiltInContent.Model, output, TestContext.Current.CancellationToken).Scenario;
        }

        long Attempts(ScenarioReport r) => long.Parse(r.Steps.First(s => s.Id == "spray").Outputs.First(o => o.Key == "attempts").Value, System.Globalization.CultureInfo.InvariantCulture);
        Attempts(Report(("nights", "1"))).Should().BeLessThan(Attempts(Report(("nights", "3"))));
        Action tooMany = () => Report(("nights", "9"));
        tooMany.Should().Throw<ScenarioPlanningException>().Which.Code.Should().Be("VY3102");
        Action unknown = () => Report(("nope", "1"));
        unknown.Should().Throw<ScenarioPlanningException>().Which.Code.Should().Be("VY3102");
    }

    // SD-AT-06: learner bundles contain no instructor material.
    [Fact]
    public void Learner_Bundle_Contains_No_Ground_Truth_From_The_Scenario()
    {
        string root = Path.Combine(_temp, "runs");
        Directory.CreateDirectory(root);
        var spec = new RunSpecification(3, ScenarioIds.RdpPasswordSpray, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 12, 1);
        var request = new GenerateRequest(spec, "sd", global::Veyra.Exporters.ExportProfiles.Native, [global::Veyra.Exporters.ExportFormatIds.EvtxXml], "01SDSDSDSDSDSDSDSDSDSDSD00", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");
        GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(root), TestContext.Current.CancellationToken);
        string directory = Path.Combine(root, run.FolderName);
        string briefing = File.ReadAllText(Path.Combine(directory, "learner", "briefing.md"));
        string questions = File.ReadAllText(Path.Combine(directory, "learner", "questions.json"));
        foreach (ScenarioFact fact in run.Summary.Scenario.Facts.Where(f => f.Key.StartsWith("bindings.", StringComparison.Ordinal) && (f.Key.EndsWith(".address", StringComparison.Ordinal) || f.Key.EndsWith(".sam", StringComparison.Ordinal) || f.Key.EndsWith(".sid", StringComparison.Ordinal) || f.Key.EndsWith(".secondaryAddress", StringComparison.Ordinal) || f.Key.EndsWith(".fqdn", StringComparison.Ordinal)) && f.Value.Length > 6))
        {
            briefing.Should().NotContain(fact.Value, fact.Key);
            questions.Should().NotContain(fact.Value, fact.Key);
        }

        foreach (ResolvedAnswer answer in run.Summary.Scenario.Answers.Where(a => a.Value.Length > 6))
        {
            briefing.Should().NotContain(answer.Value);
            questions.Should().NotContain(answer.Value);
        }

        briefing.Should().NotContain(run.Summary.Scenario.Background);
        briefing.Should().NotContain("T1110");
        string zip = Path.Combine(_temp, "learner.zip");
        BundleBuilder.Build(directory, zip, BundleKind.Learner);
        BundleBuilder.ScanLearnerBundle(zip, allowVeyraFields: false).Should().BeEmpty();
    }

    // SD-AT-07: safety lint passes for every scenario asset. Addresses and names in pack text are synthetic by construction of the loader.
    [Fact]
    public void Safety_Lint_Rejects_Real_Addresses_And_Domains_In_Scenario_Assets()
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Replace(Spray, "      An IT contractor forwarded", "      Traffic from 8.8.8.8 and an IT contractor forwarded");
        ContentLoader.Load(pack, "cli").Diagnostics.Should().Contain(d => d.Code == ContentDiagnosticCodes.AddressNotSynthetic && d.Location!.Value.File == Spray);
        var tools = MemoryPack.FromBuiltIn();
        tools.Replace(Spray, "An IT contractor", "An IT contractor using mimikatz");
        // The lint of tool names is part of the Core safety scan tests; the pack loader rejects banned placeholder words instead.
        ContentLoader.Load(tools, "cli").Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
    }

    private sealed class MemoryPack : IContentSource
    {
        private readonly SortedDictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public string DisplayName => "memory";

        public static MemoryPack FromBuiltIn()
        {
            var source = new EmbeddedContentSource();
            var pack = new MemoryPack();
            foreach (ContentFileInfo file in source.ListFiles())
            {
                using Stream stream = source.OpenRead(file.RelativePath);
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                pack._files[file.RelativePath] = memory.ToArray();
            }

            return pack;
        }

        public void Replace(string path, string find, string replace)
        {
            string text = Encoding.UTF8.GetString(_files[path]);
            text.Should().Contain(find, "the fixture must match the file: " + path);
            _files[path] = new UTF8Encoding(false).GetBytes(text.Replace(find, replace, StringComparison.Ordinal));
        }

        public void Remove(string path) => _files.Remove(path);

        public IReadOnlyList<ContentFileInfo> ListFiles() => [.. _files.Select(f => new ContentFileInfo(f.Key, f.Value.Length))];

        public Stream OpenRead(string relativePath) => new MemoryStream(_files[relativePath]);
    }
}
