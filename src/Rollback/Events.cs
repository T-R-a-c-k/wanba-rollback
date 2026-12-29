using System.Collections.Generic;
using System.Reflection;
using P2p;

// Every gameplay effect (hit, death, projectile, buff) passes through one event list per step. The host's list is the truth.
static class Events
{
    static readonly byte[] buf = new byte[8192];
    public static byte[] Pack(List<WanGodEvent> g, List<PawnEvent> p)
    {
        if (g.Count == 0 && p.Count == 0) return Empty;
        System.Array.Clear(buf, 0, buf.Length); var b = new BytePacket(buf);
        new EventManagerSnapshot { wz = new List<SelectorEvent>(), xa = p, xb = g }.blt(b); return b.dee();
    }
    public static readonly byte[] Empty = new byte[0];
    public static void Unpack(byte[] d, List<WanGodEvent> g, List<PawnEvent> p)
    {
        g.Clear(); p.Clear(); if (d.Length == 0) return;
        var s = default(EventManagerSnapshot); s.bls(new BytePacket((byte[])d.Clone())); g.AddRange(s.xb); p.AddRange(s.xa);
    }
    // What must match exactly: which events, on whom, and whole numbers. Positions may differ in the last digits.
    public static string Sig(byte[] d)
    {
        if (d.Length == 0) return ""; var g = new List<WanGodEvent>(); var p = new List<PawnEvent>(); Unpack(d, g, p); var s = new System.Text.StringBuilder();
        foreach (var e in g) s.Append('G').Append(e.cbc).Append(e.bvc).Append(';');
        foreach (var e in p)
        {
            s.Append(e.xd).Append(e.cbc); if (e.yy != null) foreach (var f in e.yy.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) if (f.FieldType == typeof(int) || f.FieldType == typeof(bool) || f.FieldType.IsEnum) s.Append(',').Append(f.GetValue(e.yy));
            s.Append(';');
        }
        return s.ToString();
    }
    public static void Apply(List<WanGodEvent> a, List<PawnEvent> b) { if (Session.Cur != null && Sim.Running) Session.Cur.OnEvents(a, b); }
}
