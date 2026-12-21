using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Veyra.Application.Runs;
using Veyra.Content;
using Veyra.Content.Catalog;
using Veyra.Content.Safety;
using Veyra.Core.Primitives;
using Veyra.Core.Scenarios;
using Veyra.Core.Validation;
using Veyra.Exporters;
using Veyra.Infrastructure.Runs;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Content;

/// <summary>Synthetic data policy acceptance tests SP-AT-01 to SP-AT-05, and the seeded-violation check of QA-7 / P1-7.</summary>
[Trait(TestTraits.Category, TestTraits.Categories.Safety)]
public sealed class SafetyLintTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "veyra-safety-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    // SP-AT-01: positive fixtures. Each rule fires on a violation and names the right code.
    [Theory]
    [InlineData(SafetyCodes.PublicAddress, "connect to 8.8.8.8 now")]
    [InlineData(SafetyCodes.PublicAddress, "peer 2606:4700:4700::1111 answered")]
    [InlineData(SafetyCodes.Domain, "resolved real-bank.com yesterday")]
    [InlineData(SafetyCodes.Email, "write to it@real-company.com please")]
    [InlineData(SafetyCodes.Phone, "call (212) 867-5309 today")]
    [InlineData(SafetyCodes.Phone, "call +44 20 7123 4567 today")]
    [InlineData(SafetyCodes.ExecutableMagic, "payload TVqQAAMAAAAEAAAA//8AALgAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData(SafetyCodes.ExecutableMagic, "bytes 4d5a90000300000004000000ffff0000")]
    [InlineData(SafetyCodes.ExecutableMagic, "bytes 7f454c4602010100000000000000")]
    [InlineData(SafetyCodes.Secret, "key AKIAABCDEFGHIJKLMNOP in use")]
    [InlineData(SafetyCodes.Secret, "token ghp_abcdefghijklmnopqrstuvwxyz0123456789 here")]
    [InlineData(SafetyCodes.Secret, "blob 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")]
    [InlineData(SafetyCodes.PrivateKey, "-----BEGIN RSA PRIVATE KEY-----")]
    [InlineData(SafetyCodes.RealTool, "ran mimikatz sekurlsa")]
    [InlineData(SafetyCodes.RealTool, "attributed to apt29")]
    [InlineData(SafetyCodes.Url, "see https://evil-site.org/login for details")]
    [InlineData(SafetyCodes.Wallet, "pay 1BoatSLRHtKNngkdXEeobR76b53LETtpyT now")]
    [InlineData(SafetyCodes.Wallet, "pay 0x32Be343B94f860124dC4fEe278FDCBD38C102D88 now")]
    [InlineData(SafetyCodes.Onion, "visit abcdefghijklmnop.onion for the key")]
    [InlineData(SafetyCodes.OffensiveScript, "(New-Object Net.WebClient).DownloadString('x') | iex (")]
    [InlineData(SafetyCodes.OffensiveScript, "powershell -EncodedCommand AAAA")]
    [InlineData(SafetyCodes.ActiveDocument, "attachment invoice.xlsm opened")]
    [InlineData(SafetyCodes.CloudAccount, "account 099720109477 owns the image")]
    [InlineData(SafetyCodes.GovernmentId, "ssn 123-45-6789 on file")]
    [InlineData(SafetyCodes.PaymentCard, "card 4532 0151 1283 0366 charged")]
    public void Each_Rule_Fires_On_A_Violation(string code, string text)
    {
        IReadOnlyList<Diagnostic> found = SafetyLint.Scan(text, LintStage.Pack, new DiagnosticLocation(File: "f.yaml"), brandRules: false);
        found.Select(d => d.Code).Should().Contain(code, text);
        found.Should().OnlyContain(d => d.Severity == DiagnosticSeverity.Error && d.Message.StartsWith("[pack]", StringComparison.Ordinal));
    }

    [Fact]
    public void The_Brand_Rule_Applies_To_Templates_Only()
    {
        const string Text = "Your PayPal account needs attention";
        SafetyLint.Scan(Text, LintStage.Pack, new DiagnosticLocation(File: "t.mustache"), brandRules: true).Select(d => d.Code).Should().Contain(SafetyCodes.Brand);
        SafetyLint.Scan(Text, LintStage.Pack, new DiagnosticLocation(File: "t.yaml"), brandRules: false).Select(d => d.Code).Should().NotContain(SafetyCodes.Brand);
    }

    // SP-AT-01: negative fixtures. Reserved and documented values pass.
    [Theory]
    [InlineData("hosts 10.20.1.10 172.16.5.4 192.168.1.1 100.64.0.9 and 198.51.100.7 203.0.113.9 192.0.2.5 198.19.255.1")]
    [InlineData("v6 fd12:3456:789a::1 2001:db8::7 3fff:abc::1 fe80::1 ::1")]
    [InlineData("names dc01.corp.willow.internal vendorhub.example build.test schemas.veyra.invalid time.windows.com ctldl.windowsupdate.com login.microsoftonline.com")]
    [InlineData("mail maria@willow.example and helpdesk@corp.willow.internal")]
    [InlineData("phone +1 212-555-0123 and (415) 555-0150 and +44 20 7946 0123 and +44 7700 900123")]
    [InlineData("see https://learn.microsoft.com/windows/release-health/ and https://schemas.veyra.invalid/v1/x.json")]
    [InlineData("ssn 000-12-3456 and 666-12-3456 and 900-12-3456")]
    [InlineData("test cards 4111111111111111 and 4242 4242 4242 4242")]
    [InlineData("account 123456789012 is random")]
    [InlineData("files userinit.exe chrome.exe nltestrk.exe windows.security dns.zeek firewall.pfsense T1110.003 10.0.22621.3880 16.0.17328.20162")]
    [InlineData("guid {54849625-5478-4994-A5BA-3E3B0328C30D} logon 0x5ade77 sid S-1-5-21-1685951509-1110501691-2933874217-1132 mac 02:ab:cd:ef:12:34")]
    [InlineData("hash SHA256=0188ea3123dd5fd987062d534601f68eefaa613a1a1368249a5be817ad9bdc0b")]
    [InlineData("commands whoami /all and net user /domain and nltest /dclist: and ipconfig /all and quser")]
    [InlineData("time 2026-03-02T14:36:00.5144257Z and 1772431366.712440")]
    public void Reserved_And_Documented_Values_Pass(string text)
    {
        IReadOnlyList<Diagnostic> found = SafetyLint.Scan(text, LintStage.Pack, new DiagnosticLocation(File: "f.yaml"), brandRules: false);
        found.Should().BeEmpty(string.Join("; ", found.Select(d => d.Code + " " + d.Message)));
    }

    [Fact]
    public void Pack_Diagnostics_Carry_Line_And_Column_And_Artifact_Diagnostics_Do_Not()
    {
        IReadOnlyList<Diagnostic> pack = SafetyLint.Scan("ok\nok\nreach 8.8.8.8 here", LintStage.Pack, new DiagnosticLocation(File: "a.yaml"), brandRules: false);
        pack.Single().Location!.Value.Line.Should().Be(3);
        pack.Single().Location!.Value.Column.Should().Be(7);
        IReadOnlyList<Diagnostic> artifact = SafetyLint.Scan("reach 8.8.8.8 here", LintStage.Artifact, new DiagnosticLocation(File: "r-1"), brandRules: false);
        artifact.Single().Location!.Value.Line.Should().BeNull();
        artifact.Single().Message.Should().StartWith("[artifact]");
    }

    [Fact]
    public void Lists_Come_From_The_Built_In_Pack_Not_From_The_Pack_Under_Validation()
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Add("catalogs/safety/extra.yaml", "apiVersion: veyra/v1\nkind: Catalog\nmetadata:\n  id: veyra.core/safety/extra\nspec:\n  type: safety\n  allowedDomains:\n    - { value: real-bank.com }\n");
        pack.Add("datasets/spray-account-names.tsv", Encoding.UTF8.GetString(pack.Read("datasets/spray-account-names.tsv")) + "real-bank.com\t1\n");
        ContentLoadResult result = ContentLoader.Load(pack, "cli");
        result.Diagnostics.Select(d => d.Code).Should().Contain(SafetyCodes.Domain, "a pack cannot allow-list its own domains");
    }

    // SP-AT-04 / QA-7: a pack with a real public IP and a base64 PE header fails with VY1501 and VY1505.
    [Fact]
    public void The_QA7_Fixture_Fails_With_VY1501_And_VY1505()
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Add("scenarios/rdp-password-spray/assets/readme.txt", "operator came from 8.8.8.8 and dropped TVqQAAMAAAAEAAAA//8AALgAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n");
        ContentLoadResult result = ContentLoader.Load(pack, "cli");
        result.Catalog.Should().BeNull();
        result.Diagnostics.Select(d => d.Code).Should().Contain([SafetyCodes.PublicAddress, SafetyCodes.ExecutableMagic]);
        result.Diagnostics.Where(d => d.Code is SafetyCodes.PublicAddress or SafetyCodes.ExecutableMagic).Should().OnlyContain(d => d.Location!.Value.File == "scenarios/rdp-password-spray/assets/readme.txt" && d.Location.Value.Line == 1);
    }

    // QA-7 / P1-7: every seeded violation is caught in a copy of the built-in pack.
    [Theory]
    [InlineData(SafetyCodes.PublicAddress, "reach 8.8.8.8")]
    [InlineData(SafetyCodes.Domain, "see real-bank.com")]
    [InlineData(SafetyCodes.Email, "mail it@real-company.com")]
    [InlineData(SafetyCodes.Phone, "call (212) 867-5309")]
    [InlineData(SafetyCodes.ExecutableMagic, "bytes 4d5a90000300000004000000ffff0000")]
    [InlineData(SafetyCodes.Secret, "key AKIAABCDEFGHIJKLMNOP")]
    [InlineData(SafetyCodes.PrivateKey, "-----BEGIN PRIVATE KEY-----")]
    [InlineData(SafetyCodes.RealTool, "dropped mimikatz")]
    [InlineData(SafetyCodes.Url, "https://evil-site.org/x")]
    [InlineData(SafetyCodes.Wallet, "pay 1BoatSLRHtKNngkdXEeobR76b53LETtpyT")]
    [InlineData(SafetyCodes.Onion, "visit abcdefghijklmnop.onion")]
    [InlineData(SafetyCodes.OffensiveScript, "x.DownloadString('y')")]
    [InlineData(SafetyCodes.ActiveDocument, "open invoice.docm")]
    [InlineData(SafetyCodes.CloudAccount, "owner 099720109477")]
    [InlineData(SafetyCodes.GovernmentId, "ssn 123-45-6789")]
    [InlineData(SafetyCodes.PaymentCard, "card 4532015112830366")]
    public void Seeded_Violations_In_A_Pack_Are_All_Caught(string code, string seeded)
    {
        var pack = MemoryPack.FromBuiltIn();
        pack.Add("scenarios/rdp-password-spray/assets/notes.txt", seeded + "\n");
        ContentLoadResult result = ContentLoader.Load(pack, "cli");
        result.Catalog.Should().BeNull();
        result.Diagnostics.Select(d => d.Code).Should().Contain(code);
    }

    // SP-AT-02: golden runs pass the generated-artifact scan with zero diagnostics.
    [Theory]
    [InlineData(ScenarioIds.RdpPasswordSpray)]
    [InlineData(ScenarioIds.StaleMobileLockouts)]
    [InlineData(ScenarioIds.AdminDiscovery)]
    public void Golden_Runs_Pass_The_Artifact_Scan(string scenario)
    {
        var spec = new RunSpecification(20260101, scenario, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 7, 12, 1);
        var request = new GenerateRequest(spec, "safety", ExportProfiles.Native, [ExportFormatIds.EvtxXml], "01SAFETYSAFETYSAFETY" + scenario.Length.ToString("D6", System.Globalization.CultureInfo.InvariantCulture), new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");
        GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(_temp), TestContext.Current.CancellationToken);
        ValidationReport safety = run.Reports.Single(r => r.Name == "safety");
        safety.Checks.Single(c => c.Id == "SAF-04").Passed.Should().BeTrue(safety.Checks.Single(c => c.Id == "SAF-04").Detail);
        safety.Errors.Should().Be(0);
    }

    // The artifact stage catches a seeded violation in generated records.
    [Fact]
    public void The_Artifact_Scanner_Catches_Seeded_Violations_In_Record_Values()
    {
        var scanner = new ArtifactSafetyScanner();
        scanner.Observe("10.20.1.10", default);
        scanner.Observe("8.8.8.8", default);
        scanner.Observe("0x5ade77", default);
        scanner.Observe("it@real-company.com", default);
        scanner.Violations.Should().Be(2);
    }

    // SP-AT-03: the synthetic Internet registry never emits an address outside §3.1, for any seed.
    [Fact]
    public void The_Synthetic_Internet_Never_Emits_An_Address_Outside_The_Reserved_Ranges()
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            global::Veyra.Core.World.WorldModel world = global::Veyra.Core.Environment.SmallBusinessGenerator.Generate(seed, 60, BuiltInContent.Model.Parts, RunSpecification.BlueprintContentId, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0));
            IEnumerable<string> addresses = world.Hosts.Select(h => h.IpAddress).Concat(world.Internet.Select(i => i.IpAddress)).Concat(world.AdversaryAddresses).Append(world.PublicFirewallAddress).Append(world.RemoteWorkerAddress);
            foreach (string address in addresses)
            {
                SafetyLint.IsReservedIpv4Address(address).Should().BeTrue(address + " (seed " + seed + ")");
                SafetyLint.Scan(address, LintStage.Artifact, default, brandRules: false).Should().BeEmpty(address);
            }

            world.Internet.Where(i => i.Browsable).Select(i => i.DomainName).Should().OnlyContain(n => n.EndsWith(".example", StringComparison.Ordinal));
        }
    }

    // SP-AT-05: every run directory and bundle contains the notice file.
    [Fact]
    public void Every_Run_And_Bundle_Contains_The_Synthetic_Data_Notice()
    {
        var spec = new RunSpecification(5, ScenarioIds.AdminDiscovery, SimInstant.FromUtc(2026, 3, 2, 6, 0, 0), 5, 10, 1);
        var request = new GenerateRequest(spec, "notice", ExportProfiles.Native, [ExportFormatIds.EvtxXml], "01NOTICENOTICENOTICENOTICE", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), "test");
        GeneratedRun run = RunService.Generate(request, new DirectoryRunLocation(_temp), TestContext.Current.CancellationToken);
        string directory = Path.Combine(_temp, run.FolderName);
        File.ReadAllText(Path.Combine(directory, "SYNTHETIC-DATA-NOTICE.txt")).Should().Contain("SYNTHETIC");
        foreach (BundleKind kind in new[] { BundleKind.Learner, BundleKind.Instructor })
        {
            string zip = Path.Combine(_temp, kind + ".zip");
            BundleBuilder.Build(directory, zip, kind);
            using System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(zip);
            archive.Entries.Select(e => e.FullName).Should().Contain("SYNTHETIC-DATA-NOTICE.txt");
        }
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

        public void Add(string path, string text) => _files[path] = new UTF8Encoding(false).GetBytes(text);

        public byte[] Read(string path) => _files[path];

        public IReadOnlyList<ContentFileInfo> ListFiles() => [.. _files.Select(f => new ContentFileInfo(f.Key, f.Value.Length))];

        public Stream OpenRead(string relativePath) => new MemoryStream(_files[relativePath]);
    }
}
