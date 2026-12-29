using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

static class Touch { public static readonly HashSet<long> Prev = new HashSet<long>(), Cur = new HashSet<long>();
    public static long Key(UnityEngine.Object a, UnityEngine.Object b) => ((long)a.GetInstanceID() << 32) ^ (uint)b.GetInstanceID(); }

static class Sim
{
    public static bool Running;     // inside one of our manual steps
    public static bool Active;      // we own the clock (battle in progress)
    public static int Mode;         // 0 naive, 1 canonical bodies, 2 canonical bodies + contact flush
    public static int Seed = 1;
    public static readonly List<a3ftgProp> Graveyard = new List<a3ftgProp>();

    static readonly Dictionary<Type, MethodInfo> fu = new Dictionary<Type, MethodInfo>();
    static readonly MethodInfo gameFU = AccessTools.Method(typeof(a3ftgGame), "FixedUpdate");
    static readonly Dictionary<a3ftgPawn, MonoBehaviour[]> comps = new Dictionary<a3ftgPawn, MonoBehaviour[]>();

    public static MonoBehaviour[] PawnComps(a3ftgPawn p)
    {
        if (comps.TryGetValue(p, out var r)) return r;
        return comps[p] = new MonoBehaviour[] { p, p.PhysicalComp, p.NumericalComp, p.BuffComp, p.PresentComp, p.PropComp, p.RandomComp, p.AnalyticsComp };
    }
    public static void Reset() { comps.Clear(); Graveyard.Clear(); Poses.Clear(); Snapshot.ClearCaches(); Touch.Prev.Clear(); Touch.Cur.Clear(); }

    public static void FU(MonoBehaviour m)
    {
        if (!m || !m.isActiveAndEnabled) return;
        var t = m.GetType();
        if (!fu.TryGetValue(t, out var mi)) fu[t] = mi = AccessTools.Method(t, "FixedUpdate");
        mi?.Invoke(m, null);
    }

    public static void Step()
    {
        Running = true;
        try
        {
            Touch.Prev.Clear(); Touch.Prev.UnionWith(Touch.Cur); Touch.Cur.Clear();
            FU(p2pWorldServer.Instance);
            UnityEngine.Random.InitState((int)H((uint)(p2pWorldServer.Instance.ServerFrame * 7 + Seed)));
            gameFU.Invoke(a3ftgGame.Instance, null);
            for (int i = 0; i < 4; i++)
            {
                var p = p2pNetEntityManager.bio(i);
                FU(p); FU(p.PresentComp); FU(p.Weapon);
                foreach (var pr in new List<a3ftgProp>(p.PropComp.PropDic.Values)) FU(pr);
            }
            FU(p2pNetEntityManager.biv());
            if (Mode >= 1) Canonicalize(null);
        }
        finally { Running = false; }
    }

    static readonly List<Rigidbody2D> flush = new List<Rigidbody2D>();
    // Values we last wrote. Unity's getters round-trip through radians, so reading them back is off by an ulp.
    public static readonly Dictionary<Rigidbody2D, Pose> Poses = new Dictionary<Rigidbody2D, Pose>();
    public static void Canonicalize(Dictionary<Rigidbody2D, Pose> known)
    {
        Eng.Sync();
        flush.Clear(); hiers.Clear();
        for (int i = 0; i < 4; i++)
        {
            var p = p2pNetEntityManager.bio(i);
            Rebuild(p.PropComp.PropDic); Rebuild(p.BuffComp.BuffDic);
            Bodies(p.transform); if (p.Weapon) Bodies(p.Weapon.transform);
            foreach (var kv in p.PropComp.PropDic) Bodies(kv.Value.transform);
        }
        saved.Clear();
        foreach (var r in flush) saved.Add(known != null && known.TryGetValue(r, out var kp) ? kp : new Pose { V = r.velocity, W = r.angularVelocity, P = r.position, R = r.rotation });
        Poses.Clear();
        if (Mode >= 2)
        {
            // Dropping colliders in reverse and re-adding them forward, twice, puts Box2D's internal contact order back where it was.
            cl.Clear();
            foreach (var h in hiers) foreach (var c in h.Cols) if (c.enabled && c.gameObject.activeInHierarchy) cl.Add(c);
            for (int k = 0; k < 2; k++)
            {
                for (int i = cl.Count - 1; i >= 0; i--) cl[i].enabled = false;
                for (int i = 0; i < cl.Count; i++) cl[i].enabled = true;
            }
            for (int i = 0; i < 4; i++)
            {
                var w = p2pNetEntityManager.bio(i).Weapon;
                if (w && w.Joint && w.Joint.enabled) { w.Joint.enabled = false; w.Joint.enabled = true; } // drops stored joint impulse
            }
        }
        for (int i = 0; i < flush.Count; i++)
        {
            var r = flush[i]; var q = saved[i]; Poses[r] = q;
            r.NeverSleep(); r.position = q.P; r.rotation = q.R;
            if (r.bodyType != RigidbodyType2D.Static) { r.velocity = q.V; r.angularVelocity = q.W; }
        }
    }
    public struct Pose { public Vector2 V, P; public float W, R; }
    static readonly List<Pose> saved = new List<Pose>();
    static readonly List<Collider2D> cl = new List<Collider2D>(); static readonly List<Snapshot.Hier> hiers = new List<Snapshot.Hier>();
    static void Bodies(Transform t) { hiers.Add(Snapshot.GetHier(t)); foreach (var r in Snapshot.GetHier(t).Bodies) if (r.Sim()) flush.Add(r); }
    static void Rebuild<T>(Dictionary<int, T> d)
    {
        if (d.Count == 0) { d.Clear(); return; }
        var l = new List<KeyValuePair<int, T>>(d); l.Sort((a, b) => a.Key.CompareTo(b.Key)); d.Clear();
        foreach (var kv in l) d.Add(kv.Key, kv.Value);
    }

    // Inputs are a pure function of (frame, player), so a replay sees the same ones.
    public static uint H(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16; return x; }
    public static PawnBufferedInput Input(int frame, int pawnId)
    {
        var r = new PawnBufferedInput { InstanceId = pawnId, LocalFrame = frame };
        if (pawnId < 0) return r;
        uint seg = H((uint)(frame / 14 * 31 + pawnId * 7919 + Seed * 104729));
        float ang = (seg % 628) / 100f + (frame % 14) * ((seg >> 12) % 2 == 0 ? .12f : -.12f);
        r.uu = (seg >> 16) % 8 == 0 ? Vector2.zero : new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
        uint b = (seg >> 20) % 10;
        r.uw = b < 4; r.uv = b < 4 && frame % 14 == 0;
        r.uy = b == 5; r.ux = b == 5 && frame % 14 == 0;
        return r;
    }

    public static readonly List<string> FN = new List<string>(), NN = new List<string>();
    static void I(List<int> n, string k, int v) { n.Add(v); NN.Add(k); }
    static void Fl(List<float> f, string k, float v) { f.Add(v); FN.Add(k); }
    public static void Record(List<float> f, List<int> n)
    {
        f.Clear(); n.Clear(); FN.Clear(); NN.Clear();
        for (int i = 0; i < 4; i++)
        {
            var p = p2pNetEntityManager.bio(i); var t = "P" + i + ".";
            I(n, t + "state", (int)p.CurrentGameState); I(n, t + "hp", p.CurrentHp); I(n, t + "shield", p.CurrentShield); I(n, t + "st", p.CurrentSt); I(n, t + "mp", p.CurrentMp); I(n, t + "ult", p.CurrentUlt);
            I(n, t + "stState", (int)p.CurrentStState); I(n, t + "rand", p.RandomComp.Index); I(n, t + "props", p.PropComp.PropDic.Count);
            foreach (var k in p.BuffComp.BuffDic.Keys) I(n, t + "buff", k);
            if (p.IsBattleAlive) Body(f, t + "body", p.Rigidbody);
            if (p.Weapon && (p.IsBattleAlive || p.IsBattleDead)) Body(f, t + "weapon", p.Weapon.Rigidbody);
            foreach (var kv in p.PropComp.PropDic) { I(n, t + "prop", kv.Key); I(n, t + "ptype", kv.Value.PropTypeId); var c = kv.Value.transform.position; var q = t + (PropType)kv.Value.PropTypeId; Fl(f, q + ".x", c.x); Fl(f, q + ".y", c.y); }
        }
    }
    static void Body(List<float> f, string k, Rigidbody2D r) { var p = r.position; Fl(f, k + ".x", p.x); Fl(f, k + ".y", p.y); Fl(f, k + ".rot", r.rotation / 57.29578f); }
}
