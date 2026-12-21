using System;
using System.Collections.Immutable;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.Time;
using Veyra.Core.World;

namespace Veyra.Core.Telemetry.Network;

/// <summary>A Zeek sensor on the LAN that logs <c>dns.log</c> for queries it sees.</summary>
internal sealed class ZeekDnsSensor : ISensor
{
    private readonly HostClock _clock;
    private readonly SinkId _sink;

    public ZeekDnsSensor(HostClock clock, SinkId sink)
    {
        _clock = clock;
        _sink = sink;
    }

    public void Render(in ObservationEnvelope observation, SensorContext context)
    {
        if (observation.Payload is not DnsQueryResolved d)
        {
            return;
        }

        var rtt = TimeSpan.FromTicks(d.RttMicroseconds * 10L);
        SimInstant seen = observation.Time + TimeSpan.FromTicks(context.Random.NextInt32(20, 90) * 10L);
        ImmutableArray<TimeSpan>.Builder ttls = ImmutableArray.CreateBuilder<TimeSpan>(d.TtlSeconds.Length);
        foreach (int ttl in d.TtlSeconds)
        {
            ttls.Add(TimeSpan.FromSeconds(ttl));
        }

        context.Write(
            _sink,
            new ZeekDnsRecord
            {
                Source = SourceIds.DnsZeek,
                Timestamp = _clock.Read(seen),
                Uid = d.ConnectionUid,
                OrigHost = d.ClientAddress,
                OrigPort = d.ClientPort,
                RespHost = d.ServerAddress,
                RespPort = 53,
                Proto = "udp",
                TransId = d.TransactionId,
                Rtt = rtt,
                Query = d.QueryName,
                QType = d.QueryType,
                QTypeName = d.QueryTypeName,
                RCode = d.ResponseCode,
                RCodeName = d.ResponseCodeName,
                RecursionDesired = true,
                RecursionAvailable = true,
                Answers = d.Answers,
                Ttls = ttls.MoveToImmutable(),
                Rejected = false,
            },
            seen + rtt);
    }
}

/// <summary>The edge firewall's <c>filterlog</c>. Only rules with logging enabled write entries.</summary>
internal sealed class PfSenseSensor : ISensor
{
    private readonly WorldHost _host;
    private readonly HostClock _clock;
    private readonly SinkId _sink;
    private readonly int _processId;

    public PfSenseSensor(WorldHost host, HostClock clock, SinkId sink, int processId)
    {
        _host = host;
        _clock = clock;
        _sink = sink;
        _processId = processId;
    }

    public void Render(in ObservationEnvelope observation, SensorContext context)
    {
        if (observation.Payload is not FirewallDecision f || !f.Logged)
        {
            return;
        }

        SimInstant writeTime = observation.Time + TimeSpan.FromTicks(context.Random.NextInt32(30, 400) * 10L);
        bool tcp = f.Protocol == "tcp";
        context.Write(
            _sink,
            new FirewallLogRecord
            {
                Source = SourceIds.FirewallPfSense,
                Timestamp = _clock.Read(writeTime),
                Host = _host.Fqdn,
                ProcessId = _processId,
                RuleNumber = f.RuleLabel switch { "rdp-forward" => 77, "default-block" => 11, _ => 100 },
                Tracker = f.RuleLabel switch { "rdp-forward" => 1000000103L, "default-block" => 1000000101L, _ => 1000000200L },
                Interface = f.Interface,
                Reason = "match",
                Action = f.Action,
                Direction = f.Direction,
                Ttl = f.Ttl,
                IpId = f.IpId,
                ProtocolName = f.Protocol,
                Length = f.PacketLength,
                SourceIp = f.SourceAddress,
                DestinationIp = f.DestinationAddress,
                SourcePort = f.SourcePort,
                DestinationPort = f.DestinationPort,
                DataLength = tcp ? 0 : f.PacketLength - 28,
                TcpFlags = tcp ? f.TcpFlags : null,
                TcpSequence = tcp ? f.Sequence : null,
                TcpWindow = tcp ? f.Window : null,
                TcpOptions = tcp ? "mss;nop;wscale;nop;nop;sackOK" : null,
            },
            writeTime);
    }
}
