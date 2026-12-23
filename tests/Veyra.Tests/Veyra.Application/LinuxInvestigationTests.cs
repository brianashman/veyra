using System;
using System.Collections.Generic;
using System.Linq;
using Veyra.Application.Investigations;
using Veyra.Application.Linux;
using Xunit;

namespace Veyra.Tests.Application;

public sealed class LinuxInvestigationTests
{
    public static TheoryData<string> Scenarios() => [.. LinuxInvestigationLibrary.ScenarioIds];

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void LogsMakeSenseOverManySeeds(string id)
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            Investigation made = LinuxInvestigationLibrary.Generate(id, seed);
            var signedIn = new HashSet<string>(StringComparer.Ordinal);
            string last = string.Empty;
            foreach (InvestigationRecord record in made.Records)
            {
                Assert.True(string.CompareOrdinal(record.Time, last) >= 0);
                last = record.Time;
                string message = Field(record, "Message");
                if (message.StartsWith("Accepted ", StringComparison.Ordinal))
                {
                    signedIn.Add(Field(record, "User"));
                }

                if (Field(record, "Program") == "sudo")
                {
                    Assert.Contains(Field(record, "User"), signedIn);
                }
            }

            var records = made.Records.ToDictionary(r => r.Id, StringComparer.Ordinal);
            Assert.InRange(made.Questions.Length, 4, 5);
            foreach (InvestigationQuestion question in made.Questions)
            {
                Assert.NotEmpty(question.Hints);
                Assert.NotEmpty(question.EvidenceRecordIds);
                Assert.All(question.EvidenceRecordIds, e => Assert.Contains(e, records.Keys));
                if (question.Options.Length > 0)
                {
                    Assert.Contains(question.Options, o => o.Id == question.Answer);
                }
                else if (question.AnswerType != "integer")
                {
                    Assert.Contains(made.Records, r => r.Fields.Any(f => f.Value.Contains(question.Answer, StringComparison.Ordinal)));
                }
                else
                {
                    string account = made.Questions.First(q => q.Id == "q-compromised-account").Answer;
                    string address = made.Questions.First(q => q.Id == "q-attacker-address").Answer;
                    int failures = made.Records.Count(r => Field(r, "Message").StartsWith($"Failed password for {account} from {address} ", StringComparison.Ordinal));
                    Assert.Equal(question.Answer, failures.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            Assert.All(made.MaliciousRecordIds, e => Assert.Contains(e, records.Keys));
            Assert.Equal(id == "linux-build-server-failures", made.MaliciousRecordIds.IsEmpty);
        }
    }

    [Fact]
    public void TheSameSeedGivesTheSameLogs()
    {
        static string Text(Investigation made) => string.Join('\n', made.Records.Select(r => r.Time + Field(r, "Message")));
        foreach (string id in LinuxInvestigationLibrary.ScenarioIds)
        {
            Assert.Equal(Text(LinuxInvestigationLibrary.Generate(id, 7)), Text(LinuxInvestigationLibrary.Generate(id, 7)));
        }
    }

    private static string Field(InvestigationRecord record, string name) => record.Fields.FirstOrDefault(f => f.Name == name)?.Value ?? string.Empty;
}
