using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.Time;
using Veyra.Core.World;

namespace Veyra.Core.Telemetry.Windows;

/// <summary>Sysmon with the <c>sysmon-minimal</c> profile: process create and terminate, and DNS for non-browser processes.</summary>
internal sealed class SysmonSensor : WindowsChannelSensor, ISensor
{
    private static readonly string[] _browserImages = ["chrome.exe", "msedge.exe", "firefox.exe"];

    private readonly WorldHost _host;
    private readonly WorldModel _world;
    private readonly HashSet<int> _events;

    public SysmonSensor(WorldHost host, WorldModel world, HostClock clock, SinkId sink, uint sysmonProcessId, ImmutableArray<int> events)
        : base(host.Fqdn, clock, sink, sysmonProcessId)
    {
        _host = host;
        _world = world;
        _events = [.. events];
    }

    public void Render(in ObservationEnvelope observation, SensorContext context)
    {
        switch (observation.Payload)
        {
            case ProcessStarted p when p.Host == _host.Id:
                Emit(observation, context, 1, 5, Fields(
                    "RuleName", "-",
                    "UtcTime", Utc(observation, context),
                    "ProcessGuid", p.ProcessGuid,
                    "ProcessId", p.ProcessId.ToString(CultureInfo.InvariantCulture),
                    "Image", p.Image,
                    "FileVersion", p.ImageInfo.FileVersion,
                    "Description", p.ImageInfo.Description,
                    "Product", p.ImageInfo.Product,
                    "Company", p.ImageInfo.Company,
                    "OriginalFileName", p.ImageInfo.OriginalFileName,
                    "CommandLine", p.CommandLine,
                    "CurrentDirectory", p.CurrentDirectory,
                    "User", p.UserName,
                    "LogonGuid", p.LogonGuid,
                    "LogonId", Hex.Lower(p.LogonId).ToUpperInvariant().Replace("0X", "0x", StringComparison.Ordinal),
                    "TerminalSessionId", p.SessionId.ToString(CultureInfo.InvariantCulture),
                    "IntegrityLevel", p.IntegrityLevel,
                    "Hashes", "SHA256=" + p.ImageInfo.Sha256,
                    "ParentProcessGuid", p.ParentProcessGuid,
                    "ParentProcessId", p.ParentProcessId.ToString(CultureInfo.InvariantCulture),
                    "ParentImage", p.ParentImage,
                    "ParentCommandLine", p.ParentCommandLine,
                    "ParentUser", p.ParentUserName));
                break;
            case ProcessExited e when e.Host == _host.Id:
                Emit(observation, context, 5, 3, Fields(
                    "RuleName", "-",
                    "UtcTime", Utc(observation, context),
                    "ProcessGuid", e.ProcessGuid,
                    "ProcessId", e.ProcessId.ToString(CultureInfo.InvariantCulture),
                    "Image", e.Image,
                    "User", e.UserName));
                break;
            case DnsQueryResolved d when d.ClientHost == _host.Id && !IsBrowser(d.ClientImage):
                Emit(observation, context, 22, 5, Fields(
                    "RuleName", "-",
                    "UtcTime", Utc(observation, context),
                    "ProcessGuid", d.ClientProcessGuid,
                    "ProcessId", d.ClientProcessId.ToString(CultureInfo.InvariantCulture),
                    "QueryName", d.QueryName,
                    "QueryStatus", d.ResponseCode == 0 ? "0" : "9003",
                    "QueryResults", QueryResults(d),
                    "Image", d.ClientImage,
                    "User", d.ClientUser));
                break;
        }
    }

    private static bool IsBrowser(string image)
    {
        foreach (string browser in _browserImages)
        {
            if (image.EndsWith(browser, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string QueryResults(DnsQueryResolved d)
    {
        StringBuilder builder = new();
        foreach (string answer in d.Answers)
        {
            builder.Append("::ffff:").Append(answer).Append(';');
        }

        return builder.ToString();
    }

    private string Utc(in ObservationEnvelope observation, SensorContext context)
    {
        SimInstant stamp = Stamp(observation.Time + Latency(context.Random, 100, 3000));
        DateTime utc = stamp.ToDateTimeUtc();
        return utc.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    private void Emit(in ObservationEnvelope observation, SensorContext context, ushort eventId, byte version, ImmutableArray<KeyValuePair<string, string>> data)
    {
        if (!_events.Contains(eventId))
        {
            return;
        }

        TimeSpan latency = Latency(context.Random, 300, 4000);
        SimInstant writeTime = observation.Time + latency;
        context.Write(
            Sink,
            new WindowsEventRecord
            {
                Source = SourceIds.WindowsSysmon,
                Timestamp = Stamp(writeTime),
                Provider = WindowsProviders.Sysmon,
                EventId = eventId,
                Version = version,
                Level = 4,
                Task = eventId,
                Opcode = 0,
                Keywords = 0x8000000000000000UL,
                ExecutionProcessId = WriterProcessId,
                ExecutionThreadId = (uint)context.Random.NextInt32(1000, 9000),
                Channel = "Microsoft-Windows-Sysmon/Operational",
                Computer = Computer,
                UserId = "S-1-5-18",
                PayloadKind = EventPayloadKind.EventData,
                Data = data,
            },
            writeTime);
    }
}

/// <summary>Remote Desktop Services connection and session manager channels.</summary>
internal sealed class TerminalServicesSensor : WindowsChannelSensor, ISensor
{
    private readonly WorldHost _host;
    private readonly SinkId _lsmSink;

    public TerminalServicesSensor(WorldHost host, HostClock clock, SinkId rcmSink, SinkId lsmSink, uint serviceProcessId)
        : base(host.Fqdn, clock, rcmSink, serviceProcessId)
    {
        _host = host;
        _lsmSink = lsmSink;
    }

    public void Render(in ObservationEnvelope observation, SensorContext context)
    {
        if (observation.Payload is not RemoteSessionEvent e || e.Host != _host.Id)
        {
            return;
        }

        string user = e.DomainName + "\\" + e.UserName;
        switch (e.Kind)
        {
            case RemoteSessionKind.ListenerReceivedConnection:
                Emit(observation, context, Sink, WindowsProviders.TerminalRcm, "Microsoft-Windows-TerminalServices-RemoteConnectionManager/Operational", 261, 4, 0x4000000000000000UL, Param("Param1", "RDP-Tcp"));
                break;
            case RemoteSessionKind.AuthenticationSucceeded:
                Emit(observation, context, Sink, WindowsProviders.TerminalRcm, "Microsoft-Windows-TerminalServices-RemoteConnectionManager/Operational", 1149, 4, 0x4000000000000000UL, Param("Param1", e.UserName, "Param2", e.DomainName, "Param3", e.Address));
                break;
            case RemoteSessionKind.SessionLogon:
                Emit(observation, context, _lsmSink, WindowsProviders.TerminalLsm, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", 21, 4, 0x1000000000000000UL, Session(user, e));
                break;
            case RemoteSessionKind.ShellStart:
                Emit(observation, context, _lsmSink, WindowsProviders.TerminalLsm, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", 22, 4, 0x1000000000000000UL, Session(user, e));
                break;
            case RemoteSessionKind.SessionLogoff:
                Emit(observation, context, _lsmSink, WindowsProviders.TerminalLsm, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", 23, 4, 0x1000000000000000UL, Session(user, e, includeAddress: false));
                break;
            case RemoteSessionKind.SessionDisconnected:
                Emit(observation, context, _lsmSink, WindowsProviders.TerminalLsm, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", 24, 4, 0x1000000000000000UL, Session(user, e));
                break;
        }
    }

    private static ImmutableArray<KeyValuePair<string, string>> Param(params string[] namesAndValues) => Fields(namesAndValues);

    private static ImmutableArray<KeyValuePair<string, string>> Session(string user, RemoteSessionEvent e, bool includeAddress = true)
        => includeAddress
            ? Fields("User", user, "SessionID", e.SessionId.ToString(CultureInfo.InvariantCulture), "Address", e.Address)
            : Fields("User", user, "SessionID", e.SessionId.ToString(CultureInfo.InvariantCulture));

    private void Emit(
        in ObservationEnvelope observation,
        SensorContext context,
        SinkId sink,
        EventProvider provider,
        string channel,
        ushort eventId,
        byte level,
        ulong keywords,
        ImmutableArray<KeyValuePair<string, string>> data)
    {
        TimeSpan latency = Latency(context.Random, 500, 20000);
        SimInstant writeTime = observation.Time + latency;
        context.Write(
            sink,
            new WindowsEventRecord
            {
                Source = SourceIds.WindowsTerminalServices,
                Timestamp = Stamp(writeTime),
                Provider = provider,
                EventId = eventId,
                Version = 0,
                Level = level,
                Task = (ushort)(eventId == 261 || eventId == 1149 ? 1 : 0),
                Opcode = 0,
                Keywords = keywords,
                ExecutionProcessId = WriterProcessId,
                ExecutionThreadId = (uint)context.Random.NextInt32(1000, 9000),
                Channel = channel,
                Computer = Computer,
                UserId = "S-1-5-18",
                PayloadKind = EventPayloadKind.UserData,
                UserDataElement = "EventXML",
                UserDataNamespace = "Event_NS",
                Data = data,
            },
            writeTime);
    }
}

/// <summary>The System channel: boot, shutdown, time change and service installation.</summary>
internal sealed class WindowsSystemSensor : WindowsChannelSensor, ISensor
{
    private readonly WorldHost _host;

    public WindowsSystemSensor(WorldHost host, HostClock clock, SinkId sink, uint eventLogProcessId)
        : base(host.Fqdn, clock, sink, eventLogProcessId)
    {
        _host = host;
    }

    public void Render(in ObservationEnvelope observation, SensorContext context)
    {
        if (observation.Payload is not SystemEvent e || e.Host != _host.Id)
        {
            return;
        }

        switch (e.Kind)
        {
            case SystemEventKind.Boot:
                Emit(observation, context, WindowsProviders.KernelGeneral, 12, 4, 0x8000000000000000UL, Fields("MajorVersion", "10", "MinorVersion", "0", "BuildVersion", "20348", "QfeVersion", "2849", "ServicePackVersion", "0", "BootMode", "0", "StartTime", Stamp(observation.Time).ToDateTimeUtc().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture)));
                Emit(observation, context, WindowsProviders.EventLog, 6005, 4, 0x80000000000000UL, Fields("Param1", "The Event log service was started."));
                break;
            case SystemEventKind.Shutdown:
                Emit(observation, context, WindowsProviders.KernelGeneral, 13, 4, 0x8000000000000000UL, Fields("StopTime", Stamp(observation.Time).ToDateTimeUtc().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture)));
                Emit(observation, context, WindowsProviders.EventLog, 6006, 4, 0x80000000000000UL, Fields("Param1", "The Event log service was stopped."));
                break;
            case SystemEventKind.TimeChanged:
                Emit(observation, context, WindowsProviders.KernelGeneral, 1, 4, 0x8000000000000000UL, Fields("NewTime", e.Detail1, "OldTime", e.Detail2));
                break;
            case SystemEventKind.ServiceInstalled:
                Emit(observation, context, WindowsProviders.ServiceControlManager, 7045, 4, 0x8080000000000000UL, Fields("ServiceName", e.Detail1, "ImagePath", e.Detail2, "ServiceType", "user mode service", "StartType", "demand start", "AccountName", "LocalSystem"));
                break;
        }
    }

    private void Emit(in ObservationEnvelope observation, SensorContext context, EventProvider provider, ushort eventId, byte level, ulong keywords, ImmutableArray<KeyValuePair<string, string>> data)
    {
        TimeSpan latency = Latency(context.Random, 500, 30000);
        SimInstant writeTime = observation.Time + latency;
        context.Write(
            Sink,
            new WindowsEventRecord
            {
                Source = SourceIds.WindowsSystem,
                Timestamp = Stamp(writeTime),
                Provider = provider,
                EventId = eventId,
                Version = 0,
                Level = level,
                Task = 0,
                Opcode = 0,
                Keywords = keywords,
                ExecutionProcessId = WriterProcessId,
                ExecutionThreadId = (uint)context.Random.NextInt32(100, 9000),
                Channel = "System",
                Computer = Computer,
                UserId = eventId == 7045 ? "S-1-5-18" : null,
                PayloadKind = EventPayloadKind.EventData,
                Data = data,
            },
            writeTime);
    }
}
