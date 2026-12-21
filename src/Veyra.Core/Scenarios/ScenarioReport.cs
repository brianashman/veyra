using System.Collections.Immutable;

namespace Veyra.Core.Scenarios;

/// <summary>Stable identifiers of the Phase 1 scenarios.</summary>
public static class ScenarioIds
{
    /// <summary>Exposed RDP password spray against the small-business blueprint.</summary>
    public const string RdpPasswordSpray = "rdp-password-spray";

    /// <summary>Benign twin: a phone with a stale password locks an account out.</summary>
    public const string StaleMobileLockouts = "stale-mobile-lockouts";

    /// <summary>Benign false positive: an administrator troubleshoots with discovery commands.</summary>
    public const string AdminDiscovery = "admin-discovery-troubleshooting";

    /// <summary>Gets all Phase 1 scenario identifiers.</summary>
    public static ImmutableArray<string> All { get; } = [RdpPasswordSpray, StaleMobileLockouts, AdminDiscovery];
}

/// <summary>A ground-truth fact of a scenario: a key and a value used for answer keys and validation.</summary>
/// <param name="Key">Stable fact key.</param>
/// <param name="Value">Fact value.</param>
public sealed record ScenarioFact(string Key, string Value);

/// <summary>What happened to one timeline step.</summary>
/// <param name="Id">Step identifier.</param>
/// <param name="Activity">Activity identifier.</param>
/// <param name="Label">Ground-truth label (Benign, BenignSuspicious or Malicious).</param>
/// <param name="Start">Start of the step (UTC, ISO 8601).</param>
/// <param name="End">End of the step (UTC, ISO 8601).</param>
/// <param name="Outcome">The outcome name, or <c>skipped</c>.</param>
/// <param name="Attack">ATT&amp;CK technique identifiers.</param>
/// <param name="Outputs">Activity outputs referenced by answer keys and templates.</param>
public sealed record StepReport(string Id, string Activity, string Label, string Start, string End, string Outcome, ImmutableArray<string> Attack, ImmutableArray<ScenarioFact> Outputs);

/// <summary>Whether an expectation held.</summary>
public enum ExpectationStatus
{
    /// <summary>The records were found as the scenario promises.</summary>
    Met,

    /// <summary>The source was deployed but the records were not found as promised.</summary>
    NotMet,

    /// <summary>The sensor posture does not deploy the source where it would see the activity.</summary>
    NotObservable,
}

/// <summary>The result of one expectation (scenario DSL §4.4).</summary>
/// <param name="Id">Expectation identifier.</param>
/// <param name="Step">The step whose records are counted.</param>
/// <param name="Source">The telemetry source.</param>
/// <param name="Status">The status.</param>
/// <param name="Count">Matching records found.</param>
/// <param name="Constraint">The count constraint, for example <c>gte 40</c>.</param>
/// <param name="Required">Whether a posture that cannot observe it is rejected.</param>
/// <param name="FirstRecord">First matching record identifier, or empty.</param>
/// <param name="LastRecord">Last matching record identifier, or empty.</param>
public sealed record ExpectationResult(string Id, string Step, string Source, ExpectationStatus Status, long Count, string Constraint, bool Required, string FirstRecord, string LastRecord);

/// <summary>The result of one detection opportunity.</summary>
/// <param name="Id">Detection identifier.</param>
/// <param name="Title">Title.</param>
/// <param name="Hits">Hits found.</param>
/// <param name="Constraint">The expected hits, for example <c>gte 1</c>.</param>
/// <param name="Passed">Whether the expectation on hits holds.</param>
/// <param name="Observable">False when none of the detection's sources is deployed.</param>
public sealed record DetectionResult(string Id, string Title, long Hits, string Constraint, bool Passed, bool Observable);

/// <summary>A hint of a question.</summary>
/// <param name="Level">Hint level.</param>
/// <param name="Text">Hint text.</param>
public sealed record HintReport(int Level, string Text);

/// <summary>A learner question. It never contains the answer.</summary>
/// <param name="Id">Question identifier.</param>
/// <param name="Prompt">The prompt.</param>
/// <param name="AnswerType">Answer type.</param>
/// <param name="Ref">Reference to the answer key entry.</param>
/// <param name="Options">Choices of a single-choice question as id and text.</param>
/// <param name="Hints">Hints in level order.</param>
public sealed record QuestionReport(string Id, string Prompt, string AnswerType, string Ref, ImmutableArray<ScenarioFact> Options, ImmutableArray<HintReport> Hints);

/// <summary>A resolved answer (instructor only).</summary>
/// <param name="Ref">Answer key entry.</param>
/// <param name="Type">Answer type.</param>
/// <param name="Value">The concrete value.</param>
/// <param name="Records">Evidence record identifiers.</param>
/// <param name="Explanation">Explanation, or empty.</param>
public sealed record ResolvedAnswer(string Ref, string Type, string Value, ImmutableArray<string> Records, string Explanation);

/// <summary>Everything a scenario run reports: narrative, timeline, expectations, detections, questions and the resolved answer key.</summary>
/// <param name="Id">Scenario identifier (short name).</param>
/// <param name="Title">Title.</param>
/// <param name="Summary">Summary.</param>
/// <param name="Briefing">Learner briefing text.</param>
/// <param name="Background">Instructor background.</param>
/// <param name="Objectives">Learning objectives.</param>
/// <param name="Family">Scenario family.</param>
/// <param name="Posture">The sensor posture of the run.</param>
/// <param name="EffectiveDifficulty">Difficulty after the run's factors.</param>
/// <param name="Steps">Timeline steps in order.</param>
/// <param name="Facts">Ground-truth facts: bindings and outputs.</param>
/// <param name="Expectations">Expectation results.</param>
/// <param name="Detections">Detection results.</param>
/// <param name="Questions">The questions.</param>
/// <param name="Answers">The resolved answers.</param>
/// <param name="InstructorNotes">Instructor notes.</param>
/// <param name="Misconfigurations">Misconfigurations the scenario relies on.</param>
public sealed record ScenarioReport(
    string Id,
    string Title,
    string Summary,
    string Briefing,
    string Background,
    ImmutableArray<string> Objectives,
    string Family,
    string Posture,
    double EffectiveDifficulty,
    ImmutableArray<StepReport> Steps,
    ImmutableArray<ScenarioFact> Facts,
    ImmutableArray<ExpectationResult> Expectations,
    ImmutableArray<DetectionResult> Detections,
    ImmutableArray<QuestionReport> Questions,
    ImmutableArray<ResolvedAnswer> Answers,
    string InstructorNotes,
    ImmutableArray<string> Misconfigurations);
