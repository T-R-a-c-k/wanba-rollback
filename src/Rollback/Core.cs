using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The part of the state both players must agree on. The host sends it now and then; the guest compares and fixes itself.
static class Core
{
    static readonly System.Reflection.FieldInfo bsf = HarmonyLib.AccessTools.Field(typeof(a3ftgPawnComponent_Prop), "bsf");
    public static int PropId(int pawn) => (int)bsf.GetValue(p2pNetEntityManager.bio(pawn).PropComp);
    public static void PropId(int pawn, int v) => bsf.SetValue(p2pNetEntityManager.bio(pawn).PropComp, v);
    public static byte[] Write()
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        for (int i = 0; i < 4; i++)
        {
            var p = p2pNetEntityManager.bio(i); w.Write((byte)p.CurrentGameState); if (!p.IsBattleAlive && !p.IsBattleDead) continue;
            var n = p.NumericalComp; w.Write(n.CurrentHp); w.Write(n.CurrentShield); w.Write(n.CurrentSt); w.Write(n.CurrentMp); w.Write(n.CurrentUlt); w.Write(n.CurrentTongQian); w.Write((byte)n.CurrentStState); w.Write((byte)p.RandomComp.Index); w.Write((byte)(p.RivalPawn ? p.RivalPawn.InstanceId : 255));
            Body(w, p.Rigidbody); Body(w, p.Weapon.Rigidbody);
            w.Write(PropId(i)); w.Write((byte)p.PropComp.PropDic.Count);
            foreach (var kv in p.PropComp.PropDic) { w.Write((ushort)kv.Key); w.Write((byte)kv.Value.PropTypeId); var t = kv.Value.transform.position; w.Write(t.x); w.Write(t.y); var rb = kv.Value.GetComponent<Rigidbody2D>(); w.Write(rb != null); if (rb) Body(w, rb); }
        }
        return ms.ToArray();
    }
    static void Body(BinaryWriter w, Rigidbody2D r)
    {
        if (!Sim.Poses.TryGetValue(r, out var q)) q = new Sim.Pose { P = r.position, R = r.rotation, V = r.velocity, W = r.angularVelocity };
        w.Write(q.P.x); w.Write(q.P.y); w.Write(q.R); w.Write(q.V.x); w.Write(q.V.y); w.Write(q.W);
    }

    // 0 = same, 1 = numbers differ, 2 = different characters alive or different projectiles
    public static int Compare(byte[] a, byte[] b, out string why)
    {
        why = ""; if (a.Length != b.Length) { why = "size " + a.Length + "/" + b.Length; return 2; }
        var x = new BinaryReader(new MemoryStream(a)); var y = new BinaryReader(new MemoryStream(b)); int res = 0;
        for (int i = 0; i < 4; i++)
        {
            int sa = x.ReadByte(), sb = y.ReadByte(); if (sa != sb) { why = "P" + i + " state " + sa + "/" + sb; return 2; }
            if (sa != (int)a3ftgPawn.GameState.BattleAlive && sa != (int)a3ftgPawn.GameState.BattleDead) continue;
            for (int k = 0; k < 6; k++) { int u = x.ReadInt32(), v = y.ReadInt32(); if (u != v) { res = 1; why += "P" + i + " n" + k + ":" + u + "/" + v + " "; } }
            if (x.ReadInt16() != y.ReadInt16()) { res = 1; why += "P" + i + " st/rand "; }
            if (x.ReadByte() != y.ReadByte()) { res = 1; why += "P" + i + " target "; }
            for (int k = 0; k < 12; k++) { float u = x.ReadSingle(), v = y.ReadSingle(); if (sa == (int)a3ftgPawn.GameState.BattleDead && k < 6) continue; bool dead = sa == (int)a3ftgPawn.GameState.BattleDead; if (Math.Abs(u - v) > ((k % 6) < 2 ? (dead ? .05f : .003f) : dead ? 1e9f : (k % 6) == 2 ? .3f : .2f)) { res = 1; why += "P" + i + " f" + k + ":" + (u - v).ToString("0.0e0") + " "; } }
            if (x.ReadInt32() != y.ReadInt32()) { res = 1; why += "P" + i + " prop counter "; }
            int c = x.ReadByte(); if (c != y.ReadByte()) { why += "P" + i + " props"; return 2; }
            for (int k = 0; k < c; k++) { int pt; if (x.ReadUInt16() != y.ReadUInt16() | (pt = x.ReadByte()) != y.ReadByte()) { why += "P" + i + " prop ids"; return 2; } float d = Math.Abs(x.ReadSingle() - y.ReadSingle()) + Math.Abs(x.ReadSingle() - y.ReadSingle()); if (d > (pt == (int)PropType.Flower ? .15f : .03f) && pt != (int)PropType.DeadPart) { res = 1; why += "P" + i + " " + (PropType)pt + " " + d.ToString("0.000") + " "; } if (x.ReadBoolean()) x.ReadBytes(24); if (y.ReadBoolean()) y.ReadBytes(24); }
        }
        return res;
    }

    public static void Apply(byte[] a)
    {
        var x = new BinaryReader(new MemoryStream(a));
        for (int i = 0; i < 4; i++)
        {
            var p = p2pNetEntityManager.bio(i); int st = x.ReadByte(); if (st != (int)a3ftgPawn.GameState.BattleAlive && st != (int)a3ftgPawn.GameState.BattleDead) continue;
            var n = p.NumericalComp; bool ok = (int)p.CurrentGameState == st;
            int hp = x.ReadInt32(), sh = x.ReadInt32(), s = x.ReadInt32(), mp = x.ReadInt32(), ul = x.ReadInt32(), tq = x.ReadInt32(); int ss = x.ReadByte(), ri = x.ReadByte(), rv = x.ReadByte();
            if (ok) { n.CurrentHp = hp; n.CurrentShield = sh; n.CurrentSt = s; n.CurrentMp = mp; n.CurrentUlt = ul; n.CurrentTongQian = tq; n.CurrentStState = (a3ftgPawn.StState)ss; p.RandomComp.cga(ri); if (rv < 4) p.RivalPawn = p2pNetEntityManager.bio(rv); }
            Set(x, ok ? p.Rigidbody : null); Set(x, ok ? p.Weapon.Rigidbody : null);
            int cnt = x.ReadInt32(); if (ok) PropId(i, cnt); int c = x.ReadByte(); var keep = new HashSet<int>();
            for (int k = 0; k < c; k++)
            {
                int id = x.ReadUInt16(); keep.Add(id); x.ReadByte(); float u = x.ReadSingle(), v = x.ReadSingle(); bool rb = x.ReadBoolean(); p.PropComp.PropDic.TryGetValue(id, out var pr);
                if (rb) Set(x, pr ? pr.GetComponent<Rigidbody2D>() : null); else if (pr) pr.transform.position = new Vector3(u, v, pr.transform.position.z);
            }
            if (ok) foreach (var id in new List<int>(p.PropComp.PropDic.Keys)) if (!keep.Contains(id)) Plugin.Bury(p.PropComp, id); // the host does not have this one
        }
        Sim.Canonicalize(new Dictionary<Rigidbody2D, Sim.Pose>(Sim.Poses));
    }
    static void Set(BinaryReader x, Rigidbody2D r)
    {
        var q = new Sim.Pose { P = new Vector2(x.ReadSingle(), x.ReadSingle()), R = x.ReadSingle(), V = new Vector2(x.ReadSingle(), x.ReadSingle()), W = x.ReadSingle() };
        if (!r) return; Sim.Poses[r] = q; r.transform.position = new Vector3(q.P.x, q.P.y, r.transform.position.z); r.transform.rotation = Quaternion.Euler(0, 0, q.R);
    }
}
