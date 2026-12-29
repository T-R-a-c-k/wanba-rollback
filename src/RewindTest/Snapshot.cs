using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// Generic state capture: copies every field of the simulation objects, plus the physics state Unity exposes.
class Snapshot
{
    class ObjSnap { public object T; public FieldInfo[] F; public object[] V; }
    class ColSnap { public object C; public object[] A, B; }
    struct BodySnap
    {
        public Rigidbody2D R; public Vector2 P, V; public float Rot, W, G, M; public RigidbodyType2D BT; public bool Sim; public bool Con;
    }
    struct TrSnap { public Transform T; public Vector3 P, S; public Quaternion R; public bool Active; }
    struct PartSnap { public GameObject G; public bool On; }
    struct ColliderSnap { public Collider2D C; public bool E; public Vector2 Off, Size; }
    struct JointSnap { public HingeJoint2D J; public bool E; }

    public class Hier { public Rigidbody2D[] Bodies; public Transform[] Trs; public Collider2D[] Cols; public HingeJoint2D[] Joints; public GameObject[] Parts; }

    static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();
    static readonly Dictionary<Transform, Hier> hierCache = new Dictionary<Transform, Hier>();
    static readonly Assembly Game = typeof(a3ftgPawn).Assembly;

    readonly List<ObjSnap> objs = new List<ObjSnap>();
    readonly List<ColSnap> cols = new List<ColSnap>();
    readonly HashSet<object> seen = new HashSet<object>(RefEq.I);
    readonly List<BodySnap> bodies = new List<BodySnap>();
    readonly List<TrSnap> trs = new List<TrSnap>();
    readonly List<ColliderSnap> colliders = new List<ColliderSnap>();
    readonly List<JointSnap> joints = new List<JointSnap>();
    readonly HashSet<a3ftgProp> props = new HashSet<a3ftgProp>();
    readonly List<PartSnap> parts = new List<PartSnap>();
    float gScale, mScale;

    class RefEq : IEqualityComparer<object>
    {
        public static readonly RefEq I = new RefEq();
        bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
        int IEqualityComparer<object>.GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }

    static FieldInfo[] Fields(Type t)
    {
        if (fieldCache.TryGetValue(t, out var r)) return r;
        var l = new List<FieldInfo>();
        for (var c = t; c != null && c.Assembly == Game; c = c.BaseType)
            foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) l.Add(f);
        return fieldCache[t] = l.ToArray();
    }

    public static Hier GetHier(Transform root)
    {
        if (hierCache.TryGetValue(root, out var h)) return h;
        h = new Hier { Bodies = root.GetComponentsInChildren<Rigidbody2D>(true), Cols = root.GetComponentsInChildren<Collider2D>(true), Joints = root.GetComponentsInChildren<HingeJoint2D>(true) };
        var set = new List<Transform> { root };
        foreach (var c in h.Cols) for (var t = c.transform; t != null && t != root; t = t.parent) if (!set.Contains(t)) set.Add(t);
        foreach (var b in h.Bodies) for (var t = b.transform; t != null && t != root; t = t.parent) if (!set.Contains(t)) set.Add(t);
        h.Trs = set.ToArray();
        return hierCache[root] = h;
    }
    public static void ClearCaches() => hierCache.Clear();

    void Visit(object o, bool root)
    {
        if (o == null) return;
        var t = o.GetType();
        if (o is Delegate || t.IsValueType || o is string) return;
        if (o is Transform tr) { Helper(tr); return; }
        if (o is IDictionary d)
        {
            if (!seen.Add(o)) return;
            var k = new object[d.Count]; var v = new object[d.Count]; int i = 0;
            foreach (DictionaryEntry e in d) { k[i] = e.Key; v[i++] = e.Value; }
            cols.Add(new ColSnap { C = o, A = k, B = v });
            foreach (var x in v) Visit(x, false);
            return;
        }
        if (o is IList li)
        {
            if (!seen.Add(o)) return;
            var a = new object[li.Count]; li.CopyTo(a, 0);
            cols.Add(new ColSnap { C = o, A = a });
            foreach (var x in a) Visit(x, false);
            return;
        }
        if (t.Assembly != Game) return;
        if (o is UnityEngine.Object && !root) return;
        if (!seen.Add(o)) return;
        var f = Fields(t); var vals = new object[f.Length];
        for (int i = 0; i < f.Length; i++) vals[i] = f[i].GetValue(o);
        objs.Add(new ObjSnap { T = o, F = f, V = vals });
        for (int i = 0; i < f.Length; i++) if (!f[i].FieldType.IsValueType) Visit(vals[i], false);
    }

    readonly HashSet<Transform> helpers = new HashSet<Transform>();
    void Helper(Transform t)
    {
        if (!t || !t.gameObject.scene.IsValid() || t.parent != null && !(t.parent.parent == null && helpers.Contains(t.parent)) || !helpers.Add(t)) return;
        if (t.GetComponentInChildren<Rigidbody2D>(true)) return;
        trs.Add(new TrSnap { T = t, P = t.localPosition, R = t.localRotation, S = t.localScale, Active = t.gameObject.activeSelf });
    }

    // Everything a fighter is built from, minus pooled effects that only visit. A death or skill may switch any of it off.
    void AddParts(Transform root)
    {
        var h = GetHier(root); if (h.Parts == null) { var l = new List<GameObject>(); foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t != root && !t.GetComponentInParent<a3EffectObject>()) l.Add(t.gameObject); h.Parts = l.ToArray(); }
        foreach (var g in h.Parts) if (g) parts.Add(new PartSnap { G = g, On = g.activeSelf });
    }
    void AddRoot(Transform root)
    {
        var h = GetHier(root);
        foreach (var t in h.Trs) trs.Add(new TrSnap { T = t, P = t.localPosition, R = t.localRotation, S = t.localScale, Active = t.gameObject.activeSelf });
        foreach (var c in h.Cols)
        {
            var s = new ColliderSnap { C = c, E = c.enabled, Off = c.Off() };
            if (c is CapsuleCollider2D cc) s.Size = cc.Size();
            colliders.Add(s);
        }
        foreach (var j in h.Joints) joints.Add(new JointSnap { J = j, E = j.enabled });
        foreach (var r in h.Bodies)
            bodies.Add(new BodySnap { R = r, P = r.position, Rot = r.rotation, V = r.velocity, W = r.angularVelocity, G = r.Grav(), M = r.mass, BT = r.bodyType, Sim = r.Sim(), Con = r.Freeze() });
    }

    public static readonly List<object> ExtraRoots = new List<object>();
    public static Snapshot Take()
    {
        var s = new Snapshot();
        foreach (var x in ExtraRoots) s.Visit(x, true);
        s.gScale = TimeScaleTree.GeneralScale; s.mScale = TimeScaleTree.MomentScale;
        s.Visit(p2pWorldServer.Instance, true);
        s.Visit(a3ftgEventManager.Instance, true);
        s.Visit(p2pNetEntityManager.biv(), true);
        s.touchPrev = new HashSet<long>(Touch.Prev); s.touchCur = new HashSet<long>(Touch.Cur);
        s.poses = new Dictionary<Rigidbody2D, Sim.Pose>(Sim.Poses);
        s.VisitDirector();
        for (int i = 0; i < 4; i++)
        {
            var p = p2pNetEntityManager.bio(i);
            foreach (var m in Sim.PawnComps(p)) s.Visit(m, true);
            s.Visit(p.Skill0, true); s.Visit(p.Skill1, true);
            s.AddRoot(p.transform); s.AddParts(p.transform);
            if (p.Weapon) { s.Visit(p.Weapon, true); s.AddRoot(p.Weapon.transform); s.AddParts(p.Weapon.transform); }
            foreach (var kv in p.PropComp.PropDic) { s.props.Add(kv.Value); s.Visit(kv.Value, true); s.AddRoot(kv.Value.transform); }
        }
        return s;
    }
    HashSet<long> touchPrev, touchCur; Dictionary<Rigidbody2D, Sim.Pose> poses;

    void VisitDirector()
    {
        var o = a3ftgMomentDirector.Instance; var f = Fields(typeof(a3ftgMomentDirector)); var v = new object[f.Length];
        for (int i = 0; i < f.Length; i++) v[i] = f[i].GetValue(o);
        objs.Add(new ObjSnap { T = o, F = f, V = v });
    }

    public static Predicate<a3ftgProp> KeepDead;
    public void Restore()
    {
        // Props born after the snapshot vanish; props that died after it come back.
        for (int i = 0; i < 4; i++)
            foreach (var pr in new List<a3ftgProp>(p2pNetEntityManager.bio(i).PropComp.PropDic.Values))
                if (!props.Contains(pr)) { pr.gameObject.SetActive(false); UnityEngine.Object.Destroy(pr.gameObject); }
        Sim.Graveyard.RemoveAll(g =>
        {
            if (props.Contains(g)) return true;
            if (KeepDead != null && KeepDead(g)) return false; // died before this save: an older save may still bring it back
            g.gameObject.SetActive(false); UnityEngine.Object.Destroy(g.gameObject); return true;
        });
        foreach (var o in objs) for (int i = 0; i < o.F.Length; i++) o.F[i].SetValue(o.T, o.V[i]);
        foreach (var c in cols)
        {
            if (c.C is IDictionary d) { d.Clear(); for (int i = 0; i < c.A.Length; i++) d.Add(c.A[i], c.B[i]); }
            else if (c.C is Array a) { for (int i = 0; i < c.A.Length; i++) a.SetValue(c.A[i], i); }
            else { var l = (IList)c.C; l.Clear(); foreach (var x in c.A) l.Add(x); }
        }
        foreach (var g in parts) if (g.G && g.G.activeSelf != g.On) g.G.SetActive(g.On);
        foreach (var t in trs)
        {
            if (!t.T) continue;
            if (t.T.gameObject.activeSelf != t.Active) t.T.gameObject.SetActive(t.Active);
            if (!t.T.localPosition.Equals(t.P) || !t.T.localRotation.Equals(t.R)) { t.T.localPosition = t.P; t.T.localRotation = t.R; }
            if (t.T.localScale.x != t.S.x || t.T.localScale.y != t.S.y) t.T.localScale = t.S;
        }
        foreach (var c in colliders)
        {
            if (c.C.enabled != c.E) c.C.enabled = c.E;
            if (!c.C.Off().Equals(c.Off)) c.C.offset = c.Off;
            if (c.C is CapsuleCollider2D cc && !cc.Size().Equals(c.Size)) cc.size = c.Size;
        }
        foreach (var j in joints) if (j.J.enabled != j.E) j.J.enabled = j.E;
        Eng.Sync();
        foreach (var b in bodies)
        {
            var r = b.R;
            if (r.bodyType != b.BT) r.bodyType = b.BT;
            if (r.Sim() != b.Sim) r.simulated = b.Sim;
            if (r.Freeze() != b.Con) r.freezeRotation = b.Con;
            if (r.Grav() != b.G) r.gravityScale = b.G;
            if (r.mass != b.M) r.mass = b.M;
            r.position = b.P; r.rotation = b.Rot;
            if (b.BT != RigidbodyType2D.Static) { r.velocity = b.V; r.angularVelocity = b.W; }
        }
        if (Sim.Mode >= 1) Sim.Canonicalize(poses);
        Touch.Prev.Clear(); Touch.Prev.UnionWith(touchPrev); Touch.Cur.Clear(); Touch.Cur.UnionWith(touchCur);
        TimeScaleTree.GeneralScale = gScale; TimeScaleTree.MomentScale = mScale;
    }

    // Debug: the whole captured state as "label value" lines, comparable between two processes.
    static string Fmt(object v, int depth = 0)
    {
        if (v == null) return "null"; if (v is float f) return f.ToString("R"); if (v is string || v.GetType().IsPrimitive || v.GetType().IsEnum) return v.ToString();
        if (v is UnityEngine.Object u) return u ? u.GetType().Name + ":" + u.name : "destroyed"; if (v is Delegate) return "delegate";
        if (v.GetType().IsValueType && depth < 3) { string s = ""; foreach (var x in v.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) s += x.Name + "=" + Fmt(x.GetValue(v), depth + 1) + ","; return s; }
        return v.GetType().Name;
    }
    public string Dump()
    {
        var b = new System.Text.StringBuilder(); int n = 0;
        foreach (var o in objs) { n++; string l = "o" + n + "." + o.T.GetType().Name; for (int i = 0; i < o.F.Length; i++) b.Append(l).Append('.').Append(o.F[i].Name).Append(' ').Append(Fmt(o.V[i])).Append('\n'); }
        n = 0; foreach (var c in cols) { b.Append("c").Append(++n).Append(' ').Append(c.C.GetType().Name).Append(' '); foreach (var x in c.A) b.Append(Fmt(x)).Append(';'); b.Append('\n'); }
        n = 0; foreach (var t in trs) if (t.T) b.Append("t").Append(++n).Append('.').Append(t.T.name).Append(' ').Append(Fmt(t.P)).Append(Fmt(t.R)).Append(Fmt(t.S)).Append(t.Active).Append('\n');
        n = 0; foreach (var c in colliders) if (c.C) b.Append("col").Append(++n).Append('.').Append(c.C.name).Append(' ').Append(c.E).Append(Fmt(c.Off)).Append(Fmt(c.Size)).Append('\n');
        n = 0; foreach (var r in bodies) if (r.R) b.Append("body").Append(++n).Append('.').Append(r.R.name).Append(' ').Append(Fmt(r.P)).Append(Fmt(r.V)).Append(Fmt(r.Rot)).Append('|').Append(Fmt(r.W)).Append('|').Append(Fmt(r.G)).Append(Fmt(r.M)).Append(r.BT).Append(r.Sim).Append(r.Con).Append('\n');
        b.Append("touch ").Append(touchCur.Count).Append('\n'); return b.ToString();
    }
}
