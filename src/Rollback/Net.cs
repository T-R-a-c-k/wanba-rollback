using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Steamworks;

interface ITransport { void Send(byte[] d); bool Recv(out byte[] d); void Close(); }

// Loopback link with artificial latency, jitter and loss, for testing two instances on one PC.
class UdpTransport : ITransport
{
    readonly Socket s; readonly EndPoint to; readonly int delay, jitter, loss; readonly Random r = new Random(5); readonly Stopwatch w = Stopwatch.StartNew();
    readonly List<KeyValuePair<double, byte[]>> q = new List<KeyValuePair<double, byte[]>>(); readonly byte[] buf = new byte[4096];
    public UdpTransport(int port, int peer, int delay, int jitter, int loss)
    {
        this.delay = delay; this.jitter = jitter; this.loss = loss; s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
        s.Bind(new IPEndPoint(IPAddress.Loopback, port)); to = new IPEndPoint(IPAddress.Loopback, peer);
    }
    void Flush() { double t = w.Elapsed.TotalMilliseconds; for (int i = 0; i < q.Count; i++) if (q[i].Key <= t) { try { s.SendTo(q[i].Value, to); } catch (SocketException) { } q.RemoveAt(i--); } }
    public void Send(byte[] d) { if (r.Next(100) >= loss) q.Add(new KeyValuePair<double, byte[]>(w.Elapsed.TotalMilliseconds + delay + r.Next(jitter + 1), d)); Flush(); }
    public bool Recv(out byte[] d) { Flush(); d = null; try { if (s.Available <= 0) return false; int n = s.Receive(buf); d = new byte[n]; Buffer.BlockCopy(buf, 0, d, 0, n); return true; } catch (SocketException) { return false; } }
    public void Close() => s.Close();
}

class SteamTransport : ITransport
{
    const int Channel = 7; // the game itself uses channel 0
    readonly CSteamID peer; public SteamTransport(ulong id) { peer = new CSteamID(id); }
    public ulong Peer => peer.m_SteamID;
    public void Send(byte[] d) => SteamNetworking.SendP2PPacket(peer, d, (uint)d.Length, d.Length > 1150 ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay, Channel);
    public bool Recv(out byte[] d)
    {
        while (SteamNetworking.IsP2PPacketAvailable(out var n, Channel))
        { d = new byte[n]; if (SteamNetworking.ReadP2PPacket(d, n, out _, out var from, Channel) && from.m_SteamID == peer.m_SteamID) return true; }
        d = null; return false;
    }
    public void Close() { }
}
