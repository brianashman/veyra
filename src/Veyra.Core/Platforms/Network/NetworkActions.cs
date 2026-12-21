using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Veyra.Core.Observations;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Core.World;

namespace Veyra.Core.Platforms.Network;

internal sealed record DnsLookupAction(HostId Client, uint ProcessId, string Image, string ProcessGuid, string User, string Name) : ActionRequest
{
    public override string Kind => "net.dns.resolve";
}

internal sealed record InternetProbeAction(string SourceAddress, int DestinationPort) : ActionRequest
{
    public override string Kind => "net.connect";
}

/// <summary>The domain controller's DNS service with a resolver cache and an upstream forwarder.</summary>
internal sealed class DnsLookupHandler : IActionHandler<DnsLookupAction>
{
    private const string Forwarder = "198.18.0.53";
    private const string Base62 = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private readonly int _portMin;
    private readonly int _portMax;
    private readonly WorldModel _world;
    private readonly Dictionary<string, SimInstant> _cache = new(StringComparer.OrdinalIgnoreCase);

    public DnsLookupHandler(WorldModel world, int ephemeralPortMin, int ephemeralPortMax)
    {
        _world = world;
        _portMin = ephemeralPortMin;
        _portMax = ephemeralPortMax - 1;
    }

    public void Handle(DnsLookupAction request, ActionContext context)
    {
        WorldHost client = _world.GetHost(request.Client);
        WorldHost dc = _world.DomainController;
        (string? address, int ttl, bool internalName) = Resolve(request.Name, context);
        bool cached = _cache.TryGetValue(request.Name, out SimInstant expiry) && expiry > context.Now;
        if (!cached && address is not null)
        {
            _cache[request.Name] = context.Now + TimeSpan.FromSeconds(ttl);
        }

        int upstreamMicros = 0;
        if (!cached && !internalName)
        {
            upstreamMicros = context.Random.NextInt32(4000, 38000);
            context.Emit(Query(null, dc.IpAddress, 53000 + context.Random.NextInt32(0, 10000), Forwarder, request, 1, "A", address, ttl, upstreamMicros, context));
        }

        int rtt = cached || internalName ? context.Random.NextInt32(180, 900) : upstreamMicros + context.Random.NextInt32(200, 700);
        var offset = TimeSpan.FromTicks(upstreamMicros * 10L);
        int port = AuthLogicPort(context);
        context.Emit(Query(request.Client, client.IpAddress, port, dc.IpAddress, request, 1, "A", address, ttl, rtt, context), offset);

        // Windows clients ask for AAAA as well; the synthetic Internet has no IPv6 records.
        context.Emit(Query(request.Client, client.IpAddress, port + 1, dc.IpAddress, request, 28, "AAAA", null, ttl, context.Random.NextInt32(180, 900), context, forceNoError: address is not null), offset + TimeSpan.FromMilliseconds(2));
    }

    private int AuthLogicPort(ActionContext context) => context.Random.NextInt32(_portMin, _portMax);

    private (string? Address, int Ttl, bool InternalName) Resolve(string name, ActionContext context)
    {
        foreach (WorldHost host in _world.Hosts)
        {
            if (string.Equals(host.Fqdn, name, StringComparison.OrdinalIgnoreCase) || string.Equals(host.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return (host.IpAddress, 1200, true);
            }
        }

        foreach (ExternalDestination destination in _world.Internet)
        {
            if (string.Equals(destination.DomainName, name, StringComparison.OrdinalIgnoreCase))
            {
                int[] ttls = [60, 120, 300, 600, 3600];
                return (destination.IpAddress, ttls[context.Random.NextInt32(0, ttls.Length)], false);
            }
        }

        return (null, 0, false);
    }

    private static DnsQueryResolved Query(
        HostId? client,
        string clientAddress,
        int clientPort,
        string serverAddress,
        DnsLookupAction request,
        int queryType,
        string queryTypeName,
        string? address,
        int ttl,
        int rttMicros,
        ActionContext context,
        bool forceNoError = false)
    {
        bool resolved = (address is not null && queryType == 1) || forceNoError;
        ImmutableArray<string> answers = address is not null && queryType == 1 ? [address] : [];
        ImmutableArray<int> ttls = answers.Length > 0 ? [ttl] : [];
        StringBuilder uid = new("C");
        for (int i = 0; i < 17; i++)
        {
            uid.Append(Base62[context.Random.NextInt32(0, Base62.Length)]);
        }

        return new DnsQueryResolved(
            client, request.ProcessId, request.Image, request.ProcessGuid, request.User, clientAddress, clientPort, serverAddress, request.Name, queryType, queryTypeName,
            resolved ? 0 : 3, resolved ? "NOERROR" : "NXDOMAIN", answers, ttls, context.Random.NextInt32(1, 65535), uid.ToString(), rttMicros);
    }
}

/// <summary>Unsolicited inbound traffic at the edge: scanners hitting the public address.</summary>
internal sealed class InternetProbeHandler : IActionHandler<InternetProbeAction>
{
    private readonly WorldModel _world;

    public InternetProbeHandler(WorldModel world) => _world = world;

    public void Handle(InternetProbeAction request, ActionContext context)
    {
        WorldHost rds = _world.RemoteDesktopServer;
        bool forwarded = request.DestinationPort == 3389;
        context.Emit(new FirewallDecision(
            forwarded ? "rdp-forward" : "default-block",
            Logged: true,
            "igb0",
            forwarded ? "pass" : "block",
            "in",
            "tcp",
            request.SourceAddress,
            context.Random.NextInt32(1025, 65535),
            forwarded ? rds.IpAddress : _world.PublicFirewallAddress,
            request.DestinationPort,
            forwarded ? 52 : 40,
            forwarded ? "S" : "S",
            context.Random.NextInt32(40, 64),
            context.Random.NextInt32(1, 65535),
            context.Random.NextInt64(1, uint.MaxValue),
            forwarded ? 64240 : 1024));
    }
}

internal static class NetworkText
{
    public static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
