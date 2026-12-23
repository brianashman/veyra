using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Primitives;
using Veyra.Core.Randomness;
using Veyra.Core.Time;

namespace Veyra.Core.Telemetry.Windows;

/// <summary>Effective advanced audit policy of a host (subset used in Phase 1).</summary>
internal sealed record WindowsAuditPolicy(
    bool LogonSuccess,
    bool LogonFailure,
    bool Logoff,
    bool SpecialLogon,
    bool CredentialValidation,
    bool KerberosAuthentication,
    bool AccountManagement,
    bool ProcessCreation,
    bool ProcessCommandLine)
{
    /// <summary>OS defaults: logon success and failure, no process creation auditing.</summary>
    public static WindowsAuditPolicy WindowsDefault { get; } = new(true, true, true, true, false, false, true, false, false);

    /// <summary>Domain controller auditing with credential validation and Kerberos.</summary>
    public static WindowsAuditPolicy DomainControllerEnhanced { get; } = new(true, true, true, true, true, true, true, true, true);

    /// <summary>Recommended baseline for member servers: includes process creation with command lines.</summary>
    public static WindowsAuditPolicy BaselineRecommended { get; } = new(true, true, true, true, false, false, true, true, true);
}

internal static class WindowsProviders
{
    public static readonly EventProvider Security = new("Microsoft-Windows-Security-Auditing", "54849625-5478-4994-a5ba-3e3b0328c30d");
    public static readonly EventProvider Sysmon = new("Microsoft-Windows-Sysmon", "5770385f-c22a-43e0-bf4c-06f5698ffbd9");
    public static readonly EventProvider TerminalRcm = new("Microsoft-Windows-TerminalServices-RemoteConnectionManager", "c76baa63-ae81-421c-b425-340b4b24157f");
    public static readonly EventProvider TerminalLsm = new("Microsoft-Windows-TerminalServices-LocalSessionManager", "5d896912-022d-40aa-a3a8-4fa5515c76d7");
    public static readonly EventProvider KernelGeneral = new("Microsoft-Windows-Kernel-General", "a68ca8b7-004f-d7b6-a698-07e2de0f1f5d");
    public static readonly EventProvider EventLog = new("EventLog", "fc65ddd8-d6ef-4962-83d5-6e5cfe9ce148");
    public static readonly EventProvider Eventlog = new("Microsoft-Windows-Eventlog", "fc65ddd8-d6ef-4962-83d5-6e5cfe9ce148");
    public static readonly EventProvider ServiceControlManager = new("Service Control Manager", "555908d1-a6d7-4695-8e1e-26931d2012f4");
}

internal static class Hex
{
    public static string Lower(ulong value) => "0x" + value.ToString("x", CultureInfo.InvariantCulture);

    public static string Guid(Guid value) => "{" + value.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant() + "}";
}

/// <summary>Common state of a Windows channel sensor: clock, sink, latency and the process that writes the channel.</summary>
internal abstract class WindowsChannelSensor
{
    protected WindowsChannelSensor(string computer, HostClock clock, SinkId sink, uint writerProcessId)
    {
        Computer = computer;
        Clock = clock;
        Sink = sink;
        WriterProcessId = writerProcessId;
    }

    protected string Computer { get; }

    protected HostClock Clock { get; }

    protected SinkId Sink { get; }

    protected uint WriterProcessId { get; }

    protected SimInstant Stamp(SimInstant trueTime) => Clock.Read(trueTime);

    protected static TimeSpan Latency(DeterministicRandom random, int minMicros, int maxMicros)
        => TimeSpan.FromTicks(random.NextInt32(minMicros, maxMicros) * 10L);

    protected static ImmutableArray<KeyValuePair<string, string>> Fields(params string[] namesAndValues)
    {
        ImmutableArray<KeyValuePair<string, string>>.Builder builder = ImmutableArray.CreateBuilder<KeyValuePair<string, string>>(namesAndValues.Length / 2);
        for (int i = 0; i < namesAndValues.Length; i += 2)
        {
            builder.Add(new KeyValuePair<string, string>(namesAndValues[i], namesAndValues[i + 1]));
        }

        return builder.MoveToImmutable();
    }
}
