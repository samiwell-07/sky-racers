using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The connection to friends: opens a room on this computer or joins one, finds rooms on the same Wi-Fi, and
/// opens the router's door for friends elsewhere if the player wants that.
/// </summary>
public sealed class Online : IDisposable
{
    private GameHost? host;
    private IDisposable? answer;
    private Discovery.Seeker? seeker;
    private Upnp? router;
    private int openPort;
    /// <summary>Counts rooms, so that a slow answer from the router is not taken for the next room's.</summary>
    private int visit;

    public GameClient? Client { get; private set; }
    public bool Hosting => host is not null;
    /// <summary>Why the last room ended, or why joining failed.</summary>
    public string Notice { get; set; } = "";
    /// <summary>For friends on the same network.</summary>
    public string WifiCode { get; private set; } = "";
    /// <summary>For friends anywhere; empty if that is not possible or not wanted.</summary>
    public string WebCode { get; private set; } = "";
    public string WebState { get; private set; } = "";

    public bool Open(RoomSettings settings, Greeting me, bool internet)
    {
        Leave();
        string key = Guid.NewGuid().ToString("N");
        try
        {
            host = new GameHost(settings, key);
        }
        catch (SocketException e)
        {
            Notice = $"This computer cannot open a room: {e.Message}";
            return false;
        }
        answer = Discovery.Answer(host);
        IPAddress? mine = MyAddress();
        WifiCode = mine is null ? "" : JoinCode.Encode(mine, host.Port);
        Client = new GameClient(new IPEndPoint(IPAddress.Loopback, host.Port), me, key);
        if (internet) OpenRouter(host.Port, ++visit);
        return true;
    }

    public void Join(IPEndPoint at, Greeting me)
    {
        Leave();
        Client = new GameClient(at, me);
    }

    public void Leave()
    {
        visit++;
        Client?.Dispose();
        host?.Dispose();
        answer?.Dispose();
        (Client, host, answer) = (null, null, null);
        WifiCode = WebCode = WebState = "";
        CloseRouter();
    }

    /// <summary>Looks for rooms on the same network while the list is on screen.</summary>
    public void Search(bool on)
    {
        if (on == seeker is not null) return;
        seeker?.Dispose();
        try
        {
            seeker = on ? new Discovery.Seeker() : null;
        }
        catch (SocketException)
        {
            seeker = null;
        }
    }

    public System.Collections.Generic.IReadOnlyList<FoundRoom> Rooms => seeker?.Rooms ?? Array.Empty<FoundRoom>();

    /// <summary>This computer's address on the network that leads outside.</summary>
    private static IPAddress? MyAddress()
    {
        try
        {
            // Nothing is sent: this only asks which way a message would take.
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect("192.0.2.1", 9);
            return ((IPEndPoint)s.LocalEndPoint!).Address;
        }
        catch (SocketException)
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        }
    }

    /// <summary>Asks the router to let friends in through one port, for as long as the room is open.</summary>
    private void OpenRouter(int port, int now)
    {
        WebState = "Asking your router...";
        Task.Run(() =>
        {
            var u = new Upnp();
            string code = "", state;
            bool open = false;
            if (u.Discover(2500) != (int)Upnp.UpnpResult.Success || u.GetGateway() is not { } gate || !gate.IsValidGateway()) state = "Your router does not allow it by itself. Friends on your Wi-Fi can still join.";
            else
            {
                open = u.AddPortMapping(port, port, "Sky Racers", "TCP", 6 * 3600) == (int)Upnp.UpnpResult.Success || u.AddPortMapping(port, port, "Sky Racers", "TCP") == (int)Upnp.UpnpResult.Success;
                if (!open) state = "Your router said no. Friends on your Wi-Fi can still join.";
                else if (!IPAddress.TryParse(u.QueryExternalAddress(), out IPAddress? outside) || !Public(outside)) state = "Your internet provider does not let friends in directly. Friends on your Wi-Fi can still join.";
                else (code, state) = (JoinCode.Encode(outside, port), "");
            }
            Callable.From(() =>
            {
                if (now != visit)
                {
                    // The room is closed again already.
                    if (open) Task.Run(() => u.DeletePortMapping(port));
                    return;
                }
                (WebCode, WebState) = (code, state);
                if (open) (router, openPort) = (u, port);
            }).CallDeferred();
        });
    }

    private void CloseRouter()
    {
        if (router is not { } u) return;
        int port = openPort;
        router = null;
        Task.Run(() => u.DeletePortMapping(port));
    }

    /// <summary>False for addresses that only exist inside a home or a provider's own network.</summary>
    private static bool Public(IPAddress a)
    {
        byte[] b = a.GetAddressBytes();
        return b.Length == 4 && !(b[0] is 0 or 10 or 127 or >= 224 || b[0] == 100 && b[1] is >= 64 and < 128 || b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168);
    }

    public void Dispose()
    {
        Leave();
        Search(false);
    }
}
