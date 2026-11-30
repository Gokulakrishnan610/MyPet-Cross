using Makaretu.Dns;

namespace Nova.Core;

/// <summary>Announces the host on the local network as _novalink._tcp, the same service Mac NOVA advertises with Bonjour.</summary>
public sealed class Advertiser : IDisposable
{
    private ServiceDiscovery? _discovery;
    private ServiceProfile? _profile;

    public void Start(string instanceName, int port)
    {
        Stop();
        _discovery = new ServiceDiscovery();
        _profile = new ServiceProfile(instanceName, NovaLink.ServiceType, (ushort)port);
        _discovery.Advertise(_profile);
        _discovery.Announce(_profile);
    }

    public void Stop()
    {
        if (_discovery is null) return;
        try { if (_profile is not null) _discovery.Unadvertise(_profile); } catch { }
        _discovery.Dispose();
        _discovery = null;
        _profile = null;
    }

    public void Dispose() => Stop();
}
