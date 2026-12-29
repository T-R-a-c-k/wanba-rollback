using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

struct Inp : IEquatable<Inp>
{
    public sbyte X, Y; public byte B;
    public bool Equals(Inp o) => X == o.X && Y == o.Y && B == o.B;
    public static Inp From(Vector2 v, bool a, bool aStay, bool u, bool uStay) => new Inp { X = (sbyte)Mathf.RoundToInt(v.x * 127), Y = (sbyte)Mathf.RoundToInt(v.y * 127), B = (byte)((a ? 1 : 0) | (aStay ? 2 : 0) | (u ? 4 : 0) | (uStay ? 8 : 0)) };
    public PawnBufferedInput To(int id) => new PawnBufferedInput { InstanceId = id, uu = new Vector2(X / 127f, Y / 127f), uv = (B & 1) != 0, uw = (B & 2) != 0, ux = (B & 4) != 0, uy = (B & 8) != 0 };
    // Guess for a frame we have not heard about: same stick and holds, no new presses.
    public Inp Predict() => new Inp { X = X, Y = Y, B = (byte)(B & 10) };
}

class Session
{
    public const int Version = 1, Delay = 2, MaxRollback = 8;
    public static Session Cur;
    public readonly bool Host; public readonly int Side; readonly ITransport net; public Func<int, Inp> Script; public int Seed, StartHp;
    public bool Started; public int F; int remoteUpTo = -1, peerAck = -1, localUpTo = -1, momentTicks, settle;
    readonly Dictionary<int, Inp> local = new Dictionary<int, Inp>(), remote = new Dictionary<int, Inp>(), used = new Dictionary<int, Inp>();
    class Saved { public Snapshot S; public int T0, T1; }
    readonly SortedDictionary<int, Saved> saves = new SortedDictionary<int, Saved>();
    readonly Dictionary<int, byte[]> cores = new Dictionary<int, byte[]>(), hostCores = new Dictionary<int, byte[]>();
    ushort token; int t0, t1, lastCoreSent, epoch; bool peerReady; int badFrom = int.MaxValue; Inp curL, curR;
    float remAdv; int remF; readonly Stopwatch clock = Stopwatch.StartNew(); uint peerStamp; double peerStampAt; public float Rtt = 50; double lastHeard; int tick;
    Inp latch; Vector2 stick;
    static readonly System.Reflection.FieldInfo zq = AccessTools.Field(typeof(TimeScaleTreeNode), "zq"), vw = AccessTools.Field(typeof(p2pWorldServer), "vw");
    static readonly System.Reflection.MethodInfo place = AccessTools.Method(typeof(a3ftgPawn), "cbj");
    // stats
    public int Rollbacks, MaxDepth, Stalls, Skips, Corrections, Structural, Resims, Moments, Spawns; public readonly List<double> TickMs = new List<double>(); public string Log = ""; public readonly SortedDictionary<int, string> Final = new SortedDictionary<int, string>();

    public Session(ITransport n, bool host, int side) 
    {
        net = n; Host = host; Side = side; Sim.Mode = 2; uint h = 17; // identifies this match, so packets of the previous or next one are ignored
        for (int i = 0; i < 4; i++) { var d = p2pNetEntityManager.bio(i).Data; h = Sim.H(h * 31 + (uint)(d.TypeId * 64 + d.RandomSeed)); }
        token = (ushort)h;
    }
    public bool Replaying; public int StepFrame;
    bool over, madeServer; // over: the result is final, so stop waiting for the other player
    bool Confirmed => over || remoteUpTo >= F - 1;
    public bool AllConfirmed => !Started || Confirmed;
    static a3ftgPlayer Pl(int s) => s == 0 ? a3ftgGame.PlayerLeft : a3ftgGame.PlayerRight;

    public void Feed(Vector2 v, bool a, bool aS, bool u, bool uS) { stick = v; var i = Inp.From(v, a, aS, u, uS); i.B |= (byte)(latch.B & 5); latch = i; }

    // Called once per fixed step for the whole battle.
    public void Tick()
    {
        tick++; Receive();
        if (!Started)
        {
            bool ready = false; try { ready = p2pNetEntityManager.bio(0).IsBattleAlive && p2pNetEntityManager.bio(2).IsBattleAlive; } catch (NullReferenceException) { }
            settle = ready ? settle + 1 : 0; ready = settle > 40; // let the spawn animation finish before the clock starts
            if (tick % 6 == 0) Hello(ready); if (!ready || !peerReady) return;
            Begin();
        }
        if (!over && Settled == F && (Pl(0).bhv() || Pl(1).bhv())) over = true;
        var sw = Stopwatch.StartNew(); Advance(); double ms = sw.Elapsed.TotalMilliseconds; TickMs.Add(ms);
        PushEvents(); SendInputs(); if (tick % 20 == 0) DumpCheck(-1); a3ftgBattleCamera.Instance.box();
    }

    void Begin()
    {
        Started = true; if (!p2pWorldServer.Instance) { p2pWorldServer.bjp(); madeServer = true; }
        p2pWorldServer.Instance.bjr();
        foreach (var n in Nodes()) { zq.SetValue(n, 0f); if (!Snapshot.ExtraRoots.Contains(n)) Snapshot.ExtraRoots.Add(n); }
        a3ftgEventManager.Instance.bun(); a3ftgMomentDirector.Instance.ResetMomentState();
        foreach (int i in new[] { 0, 2 }) ResetPawn(p2pNetEntityManager.bio(i));
        for (int f = 0; f < Delay; f++) { local[f] = remote[f] = default(Inp); } localUpTo = remoteUpTo = Delay - 1;
        if (StartHp > 0) for (int i = 0; i < 4; i += 2) p2pNetEntityManager.bio(i).NumericalComp.CurrentHp = StartHp;
        Sim.Canonicalize(null); Save(0); cores[0] = Core.Write(); if (DumpTo != null) dumps[0] = Snapshot.Take().Dump(); lastHeard = clock.Elapsed.TotalSeconds;
    }
    static TimeScaleTreeNode[] Nodes() => new[] { TimeScaleTree.Instance.General, TimeScaleTree.Instance.Moment };
    static void ResetPawn(a3ftgPawn p)
    {
        p.transform.localScale = Vector3.one; p.Weapon.transform.localScale = Vector3.one; p.WeaponRigidbody.isKinematic = false;
        p.Weapon.transform.rotation = Quaternion.Euler(0, 0, p.LeftOrRight ? 45 : 135); p.WeaponRigidbody.rotation = p.LeftOrRight ? 45 : 135;
        place.Invoke(p, new object[] { a3ftgGame.Instance.BattleView.cwq(p.Team).SpawnSocket.position }); p.Weapon.transform.position = p.Hands.position; p.WeaponRigidbody.position = p.Hands.position; p.cdl();
    }

    void Advance()
    {
        CheckHost();
        if (badFrom < F) { int b = badFrom; badFrom = int.MaxValue; Rewind(b, null); }
        badFrom = int.MaxValue; Bury();
        bool moment = a3ftgMomentDirector.Instance.InMoment, spawn = t0 >= 94 || t1 >= 94;
        if (moment || spawn)
        {
            // Cinematics and new fighters only start once both players' inputs up to here are known. The picture is frozen anyway.
            if (!Confirmed || !Verified) { Stalls++; return; }
            if (moment) { momentTicks++; stepKey = Key(F, momentTicks); Step(default(Inp), default(Inp)); if (a3ftgMomentDirector.Instance.InMoment) return; Log += "\n  cinematic f" + F + " ticks " + momentTicks; }
            else for (int s = 0; s < 2; s++) if ((s == 0 ? t0 : t1) >= 94) { if (s == 0) t0 = 0; else t1 = 0; Pl(s).bhj(); Pl(s).bhh(false); ResetPawn(Pl(s).CurrentBattlePawn); if (StartHp > 0) Pl(s).CurrentBattlePawn.NumericalComp.CurrentHp = StartHp; Spawns++; }
            FinishHalt(); return;
        }
        AdvanceNormal();
    }
    void FinishHalt()
    {
            if (momentTicks > 0) Moments++; momentTicks = 0;
            vw.SetValue(p2pWorldServer.Instance, F); a3ftgEventManager.Instance.bun(); Sim.Canonicalize(null);
            epoch = F; saves.Clear(); Save(F); cores[F] = Core.Write();
    }
    void AdvanceNormal()
    {
        if (!over && F - 1 - remoteUpTo >= MaxRollback) { Stalls++; return; }
        float adv = F - (remF + Rtt * .06f / 2); if (!over && tick % 10 == 0 && (adv - remAdv) / 2 >= 1) { Skips++; return; }
        ReadLocal(); Save(F); Sim1(F); F++; Prune();
    }

    // --- host-decided events. A step's key is its frame plus either the cinematic tick or 9999 for the normal step.
    readonly SortedDictionary<long, byte[]> applied = new SortedDictionary<long, byte[]>(); readonly Dictionary<long, byte[]> hostEv = new Dictionary<long, byte[]>();
    class Entry { public long Key; public byte[] D; public double Sent = -1; } readonly Dictionary<int, Entry> early = new Dictionary<int, Entry>();
    readonly List<Entry> log = new List<Entry>(); long pushed = -1, stepKey, evKey = -1; int evHave, evAck; public int EventFixes, Lost, CutShort;
    static long Key(int f, int moment) => f * 10000L + (moment > 0 ? moment : 9999);
    public void OnEvents(List<WanGodEvent> a, List<PawnEvent> b)
    {
        var d = Events.Pack(a, b); if (!Host && hostEv.TryGetValue(stepKey, out var h))
        {
            // Projectile ids are handed out by a counter; keep it in step with what the host really created.
            foreach (var e in b) if (e.cbc == PawnEventType.CreateProp) { int id = ((CreatePropData)(object)e.yy).yz - 1; if (id < Core.PropId(e.xd)) Core.PropId(e.xd, id); }
            d = h; var g = new List<WanGodEvent>(); var pe = new List<PawnEvent>(); Events.Unpack(d, g, pe);
            foreach (var e in pe) if (e.cbc == PawnEventType.CreateProp) Core.PropId(e.xd, ((CreatePropData)(object)e.yy).yz);
        }
        applied[stepKey] = d; if (d.Length > 0) Events.Unpack(d, a, b);
    }
    void PushEvents()
    {
        if (!Host) return;
        foreach (var kv in applied.Where(k => k.Key > pushed).ToList()) { if (kv.Key % 10000 == 9999 && kv.Key / 10000 > remoteUpTo && !over) break; log.Add(new Entry { Key = kv.Key, D = kv.Value }); pushed = kv.Key; }
        if (applied.Count > 400) foreach (var k in applied.Keys.Take(200).ToList()) applied.Remove(k);
    }
    void GotEvent(long key, byte[] d)
    {
        hostEv[key] = d; evKey = key; int f = (int)(key / 10000);
        if (f < F && applied.TryGetValue(key, out var mine) && Events.Sig(mine) != Events.Sig(d))
        {
            if (f >= epoch && f < F && key % 10000 == 9999 && (saves.Count == 0 || saves.Keys.First() <= f)) { EventFixes++; badFrom = Math.Min(badFrom, f); if (Log.Length < 2500) Log += "\n  event f" + f + " (now " + F + ") mine [" + Events.Sig(mine) + "] host [" + Events.Sig(d) + "]"; }
            else { Lost++; if (Log.Length < 2500) Log += "\n  LOST f" + f + " (now " + F + ") epoch " + epoch + " key " + key; }
        }
        if (evHave % 200 == 0) { foreach (var k in hostEv.Keys.Where(k => k / 10000 < F - 100).ToList()) hostEv.Remove(k); foreach (var k in applied.Keys.Where(k => k / 10000 < F - 100).ToList()) applied.Remove(k); }
    }
    bool Verified => Host || over || evKey >= Key(F - 1, 0);

    void ReadLocal()
    {
        while (localUpTo < F + Delay) { int f = ++localUpTo; if (Script != null) local[f] = Script(f); else { local[f] = latch; latch.B &= 10; } }
    }
    Inp Remote(int f)
    {
        if (remote.TryGetValue(f, out var r)) return r;
        return remote.TryGetValue(remoteUpTo, out r) ? r.Predict() : default(Inp);
    }
    void Sim1(int f)
    {
        var r = Remote(f); used[f] = r; StepFrame = f; stepKey = Key(f, 0); Fx.Begin(f); var l = local[f];
        Step(Side == 0 ? l : r, Side == 0 ? r : l);
        for (int s = 0; s < 2; s++) if (Pl(s).CurrentState == a3ftgPlayer.State.FirstPawnFight && Pl(s).bhw() && !a3ftgMomentDirector.Instance.InMoment) { if (s == 0) t0++; else t1++; }
        Fx.EndFrame(Replaying); cores[f + 1] = Core.Write(); if (DumpTo != null) dumps[f + 1] = Snapshot.Take().Dump();
    }
    // Debug only: on the first mismatch, both sides write their full state for the frames around it.
    public string DumpTo; readonly Dictionary<int, string> dumps = new Dictionary<int, string>(); bool dumped;
    void DumpCheck(int f)
    {
        if (DumpTo == null || dumped) return; string want = DumpTo + ".want";
        if (!Host && f >= 0) File.WriteAllText(want, f.ToString()); else if (!Host || !File.Exists(want)) { foreach (int k in dumps.Keys.Where(k => k < F - 200).ToList()) dumps.Remove(k); return; }
        if (Host) { try { f = int.Parse(File.ReadAllText(want)); } catch (Exception) { return; } }
        dumped = true; for (int k = f - 14; k <= f; k++) if (dumps.TryGetValue(k, out var t)) File.WriteAllText(DumpTo + (Host ? ".host." : ".join.") + k, t);
    }
    bool Halted => a3ftgMomentDirector.Instance.InMoment || t0 >= 94 || t1 >= 94;

    void Rewind(int to, byte[] fix)
    {
        int s = -1; foreach (var k in saves.Keys) if (k <= to) s = k; if (s < 0) return;
        Rollbacks++; MaxDepth = Math.Max(MaxDepth, F - to); int end = F; var v = saves[s]; Snapshot.KeepDead = g => Fx.Died.TryGetValue(g, out int df) && df < s; var lw = Stopwatch.StartNew(); v.S.Restore(); LoadMs += lw.Elapsed.TotalMilliseconds; LoadN++; Fx.Undestroy(s); t0 = v.T0; t1 = v.T1;
        foreach (var k in saves.Keys.Where(k => k > s).ToList()) saves.Remove(k);
        Replaying = true;
        try
        {
            for (F = s; ;)
            {
                if (fix != null && F == to) { Core.Apply(fix); cores[F] = Core.Write(); saves.Remove(F); Save(F); fix = null; }
                if (F >= end) break;
                if (F == remoteUpTo + 1 && !saves.ContainsKey(F)) Save(F); // where the next rollback will most likely land
                Sim1(F); F++; Resims++;
                if (Halted) break; // the replay reached a cinematic the first pass did not
            }
        }
        finally { Replaying = false; }
    }

    void Step(Inp l, Inp r)
    {
        Sim.Running = true; var sw = Stopwatch.StartNew();
        try
        {
            curL = l; curR = r;
            Touch.Prev.Clear(); Touch.Prev.UnionWith(Touch.Cur); Touch.Cur.Clear();
            var md = a3ftgMomentDirector.Instance; bool m = md.InMoment;
            TimeScaleTree.MomentScale = 1; TimeScaleTree.GeneralScale = m ? (md.InDieMoment ? .1f : 0f) : 1f;
            foreach (var n in Nodes()) zq.SetValue(n, (float)zq.GetValue(n) + n.Scale01 * Time.fixedDeltaTime);
            var w = p2pWorldServer.Instance; Sim.FU(w); UnityEngine.Random.InitState((int)Sim.H((uint)(w.ServerFrame * 7 + Seed)));
            PinCorpses(); Pl(0).bhl(Pl(1)); Pl(1).bhl(Pl(0));
            if (m) w.bju(false); else w.bjv(false);
            for (int i = 0; i < 4; i++)
            {
                var p = p2pNetEntityManager.bio(i); Sim.FU(p); Sim.FU(p.PresentComp); Sim.FU(p.Weapon);
                foreach (var pr in new List<a3ftgProp>(p.PropComp.PropDic.Values)) Sim.FU(pr);
            }
            Sim.FU(p2pNetEntityManager.biv()); Sim.Canonicalize(null);
        }
        finally { Sim.Running = false; StepMs += sw.Elapsed.TotalMilliseconds; StepN++; }
    }
    // The falling-down animation runs on real time, so it must not move the collider the physics uses.
    static void PinCorpses()
    {
        for (int i = 0; i < 4; i++) foreach (var pr in p2pNetEntityManager.bio(i).PropComp.PropDic.Values)
            if (pr is a3ftgProp_DeadPart) foreach (var t in Snapshot.GetHier(pr.transform).Trs) if (t != pr.transform && t.name == "Body") { t.localPosition = Vector3.zero; t.localRotation = Quaternion.identity; t.localScale = Vector3.one; }
    }
    public void Inputs(out PawnBufferedInput a, out PawnBufferedInput b)
    {
        bool m = a3ftgMomentDirector.Instance.InMoment; var l = p2pNetEntityManager.biu(true); var r = p2pNetEntityManager.biu(false);
        a = curL.To(l ? l.InstanceId : m ? 0 : -1); b = curR.To(r ? r.InstanceId : m ? 2 : -1);
    }

    public double SaveMs, LoadMs, StepMs; public int SaveN, LoadN, StepN;
    void Save(int f) { var w = Stopwatch.StartNew(); saves[f] = new Saved { S = Snapshot.Take(), T0 = t0, T1 = t1 }; SaveMs += w.Elapsed.TotalMilliseconds; SaveN++; }
    void Prune()
    {
        while (saves.Count > 40) saves.Remove(saves.Keys.First());
        int c = Settled;
        for (int f = lastFinal + 1; f <= c; f++) if (cores.TryGetValue(f, out var k)) { if (f % 10 == 0) Final[f] = Hash(k); lastFinal = f; if (Host && (f % 10 == 0 || f - epoch <= 3) && f > lastCoreSent) { lastCoreSent = f; SendCore(f, k); } }
        if (F % 60 == 0) foreach (var d in new IDictionary[] { local, remote, used, cores, hostCores }) foreach (var o in d.Keys.Cast<int>().Where(x => x < F - 90).ToList()) d.Remove(o);
    }
    // Newest frame that can no longer change. Frame F itself is still open while a cinematic or spawn is pending on it.
    int Settled => Math.Min(over ? F : remoteUpTo + 1, Halted ? F - 1 : F);
    int lastFinal = -1;
    static string Hash(byte[] b)
    {
        // hp/st/etc of each fighter plus rounded positions: readable, and tolerant of last-digit noise
        var x = new BinaryReader(new MemoryStream(b)); string s = "";
        for (int i = 0; i < 4; i++) { int st = x.ReadByte(); s += st; if (st < 3) { s += ";"; continue; } for (int k = 0; k < 6; k++) s += "," + x.ReadInt32(); x.ReadInt16(); for (int k = 0; k < 12; k++) { float v = x.ReadSingle(); if (k % 6 < 2) s += "," + v.ToString("0.00"); } x.ReadInt32(); int c = x.ReadByte(); s += "," + c + ";"; for (int k = 0; k < c; k++) { x.ReadBytes(11); if (x.ReadBoolean()) x.ReadBytes(24); } }
        return s;
    }

    // Guest: does our settled past match the host's?
    void CheckHost()
    {
        if (Host || over || momentTicks > 0 || hostCores.Count == 0) return;
        foreach (int f in hostCores.Keys.OrderBy(k => k).ToList())
        {
            if (f > Settled) break; var h = hostCores[f]; hostCores.Remove(f);
            if (f < epoch || badFrom < f || !cores.TryGetValue(f, out var mine)) continue;
            int d = Core.Compare(h, mine, out var why); if (d == 0) continue; DumpCheck(f);
            Corrections++; if (d == 2) Structural++; if (Log.Length < 2500) Log += "\n  fix f" + f + " (now " + F + ") " + why.Substring(0, Math.Min(150, why.Length));
            Rewind(f, h); if (Halted) return;
        }
    }
    void Bury()
    {
        int c = Math.Min(over ? F : remoteUpTo + 1, F); Fx.Settle(saves.Count == 0 ? c : Math.Min(c, saves.Keys.First()));
        foreach (var g in Sim.Graveyard.ToList()) if (!Fx.Died.TryGetValue(g, out int f) || f < c && (saves.Count == 0 || f < saves.Keys.First())) { Sim.Graveyard.Remove(g); Fx.Died.Remove(g); if (g) { g.gameObject.SetActive(true); g.Destroy(); } }
    }

    // --- wire format
    void Hello(bool ready) { net.Send(new[] { (byte)'H', (byte)token, (byte)(token >> 8), (byte)Version, (byte)(ready ? 1 : 0) }); }
    void SendInputs()
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms); w.Write((byte)'I'); w.Write(token); w.Write(F); w.Write(F - (remF + Rtt * .06f / 2));
        w.Write((uint)clock.ElapsedMilliseconds); w.Write(peerStamp); w.Write((ushort)Math.Min(60000, clock.Elapsed.TotalMilliseconds - peerStampAt));
        w.Write(remoteUpTo); int s = Math.Max(peerAck + 1, localUpTo - 60); w.Write(s); w.Write((byte)(localUpTo - s + 1));
        for (int f = s; f <= localUpTo; f++) { var i = local[f]; w.Write(i.X); w.Write(i.Y); w.Write(i.B); }
        w.Write(evHave); int room = 850; double now = clock.Elapsed.TotalMilliseconds; var pick = new List<int>(); // new entries, plus those whose receipt is overdue
        for (int e = evAck; e < log.Count && pick.Count < 200; e++) { var g = log[e]; if (g.Sent >= 0 && now - g.Sent < Rtt * 1.25 + 35) continue; if (pick.Count > 0 && room < g.D.Length + 12) break; room -= g.D.Length + 12; g.Sent = now; pick.Add(e); }
        w.Write((byte)pick.Count);
        foreach (int e in pick) { w.Write(e); w.Write((int)(log[e].Key / 10000)); w.Write((ushort)(log[e].Key % 10000)); w.Write((ushort)log[e].D.Length); w.Write(log[e].D); }
        net.Send(ms.ToArray());
    }
    void SendCore(int f, byte[] k) { var ms = new MemoryStream(); var w = new BinaryWriter(ms); w.Write((byte)'C'); w.Write(token); w.Write(f); w.Write(k); net.Send(ms.ToArray()); }
    public double Silence => clock.Elapsed.TotalSeconds - lastHeard;
    void Receive()
    {
        while (net.Recv(out var d))
        {
            if (d.Length < 5) continue; var r = new BinaryReader(new MemoryStream(d)); char t = (char)r.ReadByte(); if (r.ReadUInt16() != token) continue; lastHeard = clock.Elapsed.TotalSeconds;
            if (t == 'H') { if (r.ReadByte() == Version && r.ReadByte() == 1) peerReady = true; }
            else if (t == 'C' && !Host) { int f = r.ReadInt32(); hostCores[f] = r.ReadBytes(d.Length - 7); }
            else if (t == 'I')
            {
                peerReady = true; if (!Started) continue;
                int rf = r.ReadInt32(); float ra = r.ReadSingle(); uint st = r.ReadUInt32(), echo = r.ReadUInt32(); int hold = r.ReadUInt16(); int ack = r.ReadInt32();
                if (rf >= remF) { remF = rf; remAdv = ra; } if (st > peerStamp) { peerStamp = st; peerStampAt = clock.Elapsed.TotalMilliseconds; }
                if (echo > 0) Rtt = Mathf.Lerp(Rtt, Math.Max(0, clock.ElapsedMilliseconds - echo - hold), .05f);
                peerAck = Math.Max(peerAck, ack); int s = r.ReadInt32(), n = r.ReadByte();
                for (int f = s; f < s + n; f++)
                {
                    var i = new Inp { X = r.ReadSByte(), Y = r.ReadSByte(), B = r.ReadByte() }; if (f != remoteUpTo + 1) continue;
                    remote[f] = i; remoteUpTo = f; if (f < F && used.TryGetValue(f, out var u) && !u.Equals(i)) badFrom = Math.Min(badFrom, f);
                }
                evAck = Math.Max(evAck, r.ReadInt32()); int m = r.ReadByte();
                while (m-- > 0) { int e = r.ReadInt32(); long k = r.ReadInt32() * 10000L; k += r.ReadUInt16(); var b = r.ReadBytes(r.ReadUInt16()); if (e < evHave || Host) continue; early[e] = new Entry { Key = k, D = b }; }
                while (early.TryGetValue(evHave, out var en)) { early.Remove(evHave++); GotEvent(en.Key, en.D); }
            }
        }
    }
    // After our match is over the other PC may still need our last inputs, so keep sending them briefly.
    static Session closing; static double closeAt;
    public static void Linger() { if (closing == null) return; closing.Receive(); closing.SendInputs(); if (closing.clock.Elapsed.TotalSeconds > closeAt) { closing.net.Close(); closing = null; } }
    public static void StopLinger() { if (closing != null) { closing.net.Close(); closing = null; } }
    public void End()
    {
        StopLinger(); if (Started) { closing = this; closeAt = clock.Elapsed.TotalSeconds + 2; } else net.Close();
        if (madeServer) p2pWorldServer.bjq();
        Fx.Settle(int.MaxValue); Snapshot.ExtraRoots.Clear(); Sim.Reset(); Fx.Reset(); Sim.Active = false; }
}

// Sounds and effects during a replay: reuse what this frame already played instead of playing it twice.
static class Fx
{
    public static readonly Dictionary<a3ftgProp, int> Died = new Dictionary<a3ftgProp, int>();
    static readonly Dictionary<string, a3EffectObject> made = new Dictionary<string, a3EffectObject>(); static readonly Dictionary<string, int> nth = new Dictionary<string, int>(); static readonly Queue<KeyValuePair<int, string>> order = new Queue<KeyValuePair<int, string>>(); static int frame;
    // Objects the game destroys during a frame that may still be undone are only destroyed once it is final.
    static readonly List<KeyValuePair<int, GameObject>> doomed = new List<KeyValuePair<int, GameObject>>();
    public static bool DestroyPre(UnityEngine.Object __0)
    {
        if (!Sim.Running || Session.Cur == null || !(__0 is GameObject g)) return true; doomed.Add(new KeyValuePair<int, GameObject>(frame, g)); return false;
    }
    public static void Undestroy(int f) => doomed.RemoveAll(d => d.Key >= f);
    public static void Settle(int f) { foreach (var d in doomed) if (d.Key < f && d.Value) UnityEngine.Object.Destroy(d.Value); doomed.RemoveAll(d => d.Key < f); }
    // Effects a wrong guess created and the corrected replay did not ask for again are removed.
    static readonly HashSet<string> asked = new HashSet<string>();
    public static void EndFrame(bool replay)
    {
        if (replay) foreach (var kv in order) if (kv.Key == frame && kv.Value.Contains("|e:") && !asked.Contains(kv.Value) && made.TryGetValue(kv.Value, out var e)) { if (e && e.gameObject.activeInHierarchy) e.dbk(); made.Remove(kv.Value); }
        asked.Clear();
    }
    public static void Begin(int f) { frame = f; nth.Clear(); asked.Clear(); while (order.Count > 0 && order.Peek().Key < f - 40) made.Remove(order.Dequeue().Value); }
    public static void Reset() { made.Clear(); nth.Clear(); order.Clear(); Died.Clear(); }
    static string Key(string n) { nth.TryGetValue(n, out int c); nth[n] = c + 1; return frame + "|" + n + "|" + c; }
    static bool On => Sim.Running && Session.Cur != null && Session.Cur.Started && !a3ftgMomentDirector.Instance.InMoment;
    public static bool SoundPre(object[] __args)
    {
        if (!On) return true; var k = Key("s:" + __args[0]); if (made.ContainsKey(k)) return false;
        made[k] = null; order.Enqueue(new KeyValuePair<int, string>(frame, k)); return true;
    }
    public static bool EffectPre(string a, ref a3EffectObject __result, ref string __state)
    {
        __state = null; if (!On) return true; __state = Key("e:" + a); asked.Add(__state);
        if (made.TryGetValue(__state, out var e) && e && e.gameObject.activeInHierarchy) { __result = e; __state = null; return false; } return true;
    }
    public static void EffectPost(a3EffectObject __result, string __state) { if (__state != null) { made[__state] = __result; order.Enqueue(new KeyValuePair<int, string>(frame, __state)); } }
}
