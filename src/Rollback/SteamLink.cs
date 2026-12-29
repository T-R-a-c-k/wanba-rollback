using System;
using Steamworks;
using UnityEngine;

// Finds out, while both players are still in the lobby, whether the other side runs the same mod version.
static class SteamLink
{
    static ulong peer; static bool heard, mutual; static float next;
    static ulong Other()
    {
        var s = a3ftgSteamP2pSession.Instance; if (!s || s.ObPeerId != 0 || s.LeftPeerId == 0 || s.RightPeerId == 0) return 0; // spectators: use the normal netcode
        return s.SelfId == s.LeftPeerId ? s.RightPeerId : s.SelfId == s.RightPeerId ? s.LeftPeerId : 0;
    }
    public static void Update()
    {
        if (Session.Cur != null || !a3ftgSteamP2pSession.Instance) return;
        ulong o = Other(); if (o != peer) { peer = o; heard = mutual = false; } if (peer == 0 || Time.realtimeSinceStartup < next) return;
        next = Time.realtimeSinceStartup + .5f; var t = new SteamTransport(peer);
        while (t.Recv(out var d)) if (d.Length == 3 && d[0] == 'V' && d[1] == Session.Version) { heard = true; if (d[2] == 1) mutual = true; }
        t.Send(new[] { (byte)'V', (byte)Session.Version, (byte)(heard ? 1 : 0) });
    }
    public static void BattleStart()
    {
        var m = a3ftgBoot.CurrentGameModeType; if (m != GameModeType.OnlineServer && m != GameModeType.OnlineClient) return;
        if (!mutual || peer == 0 || Other() != peer) { Debug.Log("[Rollback] other player does not have the mod: normal netcode"); return; }
        var s = a3ftgSteamP2pSession.Instance; Session.Cur = new Session(new[] { new Link { Who = s.SelfId == s.LeftPeerId ? 1 : 0, Net = new SteamTransport(peer) } }, s.IsServer, s.SelfId == s.LeftPeerId ? 0 : 1, 2) { Seed = 1 };
        Debug.Log("[Rollback] rollback match, side " + Session.Cur.Side);
    }
}
