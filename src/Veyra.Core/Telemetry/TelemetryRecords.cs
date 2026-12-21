using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Veyra.Core.Primitives;

namespace Veyra.Core.Telemetry;

/// <summary>Source identifiers of the Phase 1 telemetry sources.</summary>
public static class SourceIds
{
    /// <summary>Windows Security channel.</summary>
    public const string WindowsSecurity = "windows.security";

    /// <summary>Sysinternals Sysmon operational channel.</summary>
    public const string WindowsSysmon = "windows.sysmon";

    /// <summary>Terminal Services session and connection manager channels.</summary>
    public const string WindowsTerminalServices = "windows.terminalservices";

    /// <summary>Windows System channel.</summary>
    public const string WindowsSystem = "windows.system";

    /// <summary>Zeek dns.log.</summary>
    public const string DnsZeek = "dns.zeek";

    /// <summary>pfSense filterlog.</summary>
    public const string FirewallPfSense = "firewall.pfsense";
}

/// <summary>A deployed log destination: one file or channel on one host or appliance.</summary>
/// <param name="Id">Run-scoped sink ordinal.</param>
/// <param name="Name">Stable path-like name, for example <c>HV-RDS-01/Security</c>.</param>
/// <param name="Source">Source identifier from <see cref="SourceIds"/>.</param>
/// <param name="Host">Host or appliance that writes the sink.</param>
/// <param name="Channel">Channel or log name, for example <c>Security</c> or <c>dns</c>.</param>
/// <param name="InitialSequence">Native sequence (for example EventRecordID) before the first record, derived from host age.</param>
public sealed record SinkInfo(SinkId Id, string Name, string Source, string Host, string Channel, long InitialSequence);

/// <summary>Base type of all source-native records. Formatting happens in Exporters.</summary>
public abstract record TelemetryRecord
{
    /// <summary>Gets the source schema identifier.</summary>
    public required string Source { get; init; }

    /// <summary>Gets the native timestamp: the recording clock's reading, truncated to native precision.</summary>
    public required SimInstant Timestamp { get; init; }
}

/// <summary>Provider name and manifest GUID of a Windows event.</summary>
/// <param name="Name">Provider name.</param>
/// <param name="ProviderGuid">Provider GUID in lower-case canonical form without braces.</param>
public sealed record EventProvider(string Name, string ProviderGuid);

/// <summary>A Windows event as written to a channel, before serialization.</summary>
public sealed record WindowsEventRecord : TelemetryRecord
{
    /// <summary>Gets the provider.</summary>
    public required EventProvider Provider { get; init; }

    /// <summary>Gets the event identifier.</summary>
    public required ushort EventId { get; init; }

    /// <summary>Gets the template version.</summary>
    public required byte Version { get; init; }

    /// <summary>Gets the level.</summary>
    public required byte Level { get; init; }

    /// <summary>Gets the task.</summary>
    public required ushort Task { get; init; }

    /// <summary>Gets the opcode.</summary>
    public required byte Opcode { get; init; }

    /// <summary>Gets the keywords bit mask.</summary>
    public required ulong Keywords { get; init; }

    /// <summary>Gets the correlation activity identifier, when the provider sets one.</summary>
    public string? ActivityId { get; init; }

    /// <summary>Gets the writer process identifier.</summary>
    public required uint ExecutionProcessId { get; init; }

    /// <summary>Gets the writer thread identifier.</summary>
    public required uint ExecutionThreadId { get; init; }

    /// <summary>Gets the channel name.</summary>
    public required string Channel { get; init; }

    /// <summary>Gets the host DNS name.</summary>
    public required string Computer { get; init; }

    /// <summary>Gets the security identifier recorded in the System element, if any.</summary>
    public string? UserId { get; init; }

    /// <summary>Gets the payload kind: <c>EventData</c> or <c>UserData</c>.</summary>
    public required EventPayloadKind PayloadKind { get; init; }

    /// <summary>Gets the UserData wrapper element name (for example <c>EventXML</c>); null for EventData.</summary>
    public string? UserDataElement { get; init; }

    /// <summary>Gets the UserData namespace; null for EventData.</summary>
    public string? UserDataNamespace { get; init; }

    /// <summary>Gets the payload values in manifest template order.</summary>
    public required ImmutableArray<KeyValuePair<string, string>> Data { get; init; }
}

/// <summary>Whether a Windows event carries EventData or UserData.</summary>
public enum EventPayloadKind
{
    /// <summary>A flat list of named Data elements.</summary>
    EventData,

    /// <summary>A provider-defined element with a namespace.</summary>
    UserData,
}

/// <summary>A Zeek dns.log entry.</summary>
public sealed record ZeekDnsRecord : TelemetryRecord
{
    /// <summary>Gets the connection UID.</summary>
    public required string Uid { get; init; }

    /// <summary>Gets the originator address.</summary>
    public required string OrigHost { get; init; }

    /// <summary>Gets the originator port.</summary>
    public required int OrigPort { get; init; }

    /// <summary>Gets the responder address.</summary>
    public required string RespHost { get; init; }

    /// <summary>Gets the responder port.</summary>
    public required int RespPort { get; init; }

    /// <summary>Gets the transport protocol.</summary>
    public required string Proto { get; init; }

    /// <summary>Gets the DNS transaction identifier.</summary>
    public required int TransId { get; init; }

    /// <summary>Gets the round-trip time, or null when no reply was seen.</summary>
    public TimeSpan? Rtt { get; init; }

    /// <summary>Gets the query name.</summary>
    public required string Query { get; init; }

    /// <summary>Gets the query type number.</summary>
    public required int QType { get; init; }

    /// <summary>Gets the query type name.</summary>
    public required string QTypeName { get; init; }

    /// <summary>Gets the response code, or null when no reply was seen.</summary>
    public int? RCode { get; init; }

    /// <summary>Gets the response code name, or null when no reply was seen.</summary>
    public string? RCodeName { get; init; }

    /// <summary>Gets a value indicating whether recursion was desired.</summary>
    public required bool RecursionDesired { get; init; }

    /// <summary>Gets a value indicating whether recursion was available.</summary>
    public bool? RecursionAvailable { get; init; }

    /// <summary>Gets the answers, parallel to <see cref="Ttls"/>.</summary>
    public required ImmutableArray<string> Answers { get; init; }

    /// <summary>Gets the answer TTLs in seconds, parallel to <see cref="Answers"/>.</summary>
    public required ImmutableArray<TimeSpan> Ttls { get; init; }

    /// <summary>Gets a value indicating whether the query was rejected.</summary>
    public required bool Rejected { get; init; }
}

/// <summary>A pfSense <c>filterlog</c> entry for an IPv4 TCP or UDP packet.</summary>
public sealed record FirewallLogRecord : TelemetryRecord
{
    /// <summary>Gets the appliance host name.</summary>
    public required string Host { get; init; }

    /// <summary>Gets the logging process identifier.</summary>
    public required int ProcessId { get; init; }

    /// <summary>Gets the rule number.</summary>
    public required int RuleNumber { get; init; }

    /// <summary>Gets the tracker identifier of the rule.</summary>
    public required long Tracker { get; init; }

    /// <summary>Gets the real interface name.</summary>
    public required string Interface { get; init; }

    /// <summary>Gets the reason (for example <c>match</c>).</summary>
    public required string Reason { get; init; }

    /// <summary>Gets the action: <c>pass</c> or <c>block</c>.</summary>
    public required string Action { get; init; }

    /// <summary>Gets the direction: <c>in</c> or <c>out</c>.</summary>
    public required string Direction { get; init; }

    /// <summary>Gets the IPv4 time-to-live.</summary>
    public required int Ttl { get; init; }

    /// <summary>Gets the IPv4 identification.</summary>
    public required int IpId { get; init; }

    /// <summary>Gets the IP protocol name: <c>tcp</c> or <c>udp</c>.</summary>
    public required string ProtocolName { get; init; }

    /// <summary>Gets the IP total length.</summary>
    public required int Length { get; init; }

    /// <summary>Gets the source address.</summary>
    public required string SourceIp { get; init; }

    /// <summary>Gets the destination address.</summary>
    public required string DestinationIp { get; init; }

    /// <summary>Gets the source port.</summary>
    public required int SourcePort { get; init; }

    /// <summary>Gets the destination port.</summary>
    public required int DestinationPort { get; init; }

    /// <summary>Gets the transport payload length.</summary>
    public required int DataLength { get; init; }

    /// <summary>Gets the TCP flags letters (for example <c>S</c>); null for UDP.</summary>
    public string? TcpFlags { get; init; }

    /// <summary>Gets the TCP sequence number; null for UDP.</summary>
    public long? TcpSequence { get; init; }

    /// <summary>Gets the TCP window; null for UDP.</summary>
    public int? TcpWindow { get; init; }

    /// <summary>Gets the TCP options in filterlog notation; null for UDP.</summary>
    public string? TcpOptions { get; init; }
}
