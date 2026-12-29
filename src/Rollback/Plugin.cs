using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("wanba.rollback", "Wanba Rollback", "0.1.0")]
public class Plugin : BaseUnityPlugin
{
    static Harmony h; static int errors; static string firstErr = ""; static int matches;
    static string Env(string k, string d) => Environment.GetEnvironmentVariable(k) ?? d;
    static readonly string Dev = Env("RB_DEV", ""); static string outFile; static float seconds, firstTick = -1, start; static bool wasBattle;
    static void P(MethodBase m, string pre, string post = null, Type t = null) { t = t ?? typeof(Plugin); try { h.Patch(m, pre == null ? null : new HarmonyMethod(t, pre), post == null ? null : new HarmonyMethod(t, post)); } catch (Exception e) { UnityEngine.Debug.LogWarning("patch failed " + m?.DeclaringType + "." + m?.Name + ": " + e.Message); } }
    static void Err(string s) { errors++; if (firstErr.Length < 2500 && !firstErr.Contains(s.Substring(0, Math.Min(90, s.Length)))) firstErr += "\n  " + s.Substring(0, Math.Min(600, s.Length)); }

    void Awake()
    {
        h = new Harmony("wanba.rollback"); Logger.LogInfo("Wanba Rollback " + Info.Metadata.Version + " loaded, protocol " + Session.Version); Eng.Background(); const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
        // The game refuses to boot if its folder holds any file it does not know (i.e. a mod loader). Steam ownership check is left alone.
        P(AccessTools.Method(typeof(a3ftgMultiPlatformManager), "caj"), nameof(FolderOk));
        P(AccessTools.Method(typeof(a3ftgGame), "FixedUpdate"), nameof(Watch)); P(AccessTools.Method(typeof(a3ftgGameState_Battle), "Update"), nameof(GameTick));
        P(AccessTools.Method(typeof(UnityEngine.Object), "Destroy", new[] { typeof(UnityEngine.Object) }), nameof(Fx.DestroyPre), null, typeof(Fx));
        P(AccessTools.Method(typeof(TimeScaleTreeNode), "Update"), nameof(NotInSession));
        foreach (var t in new[] { typeof(p2pWorldServer), typeof(a3ftgPawn), typeof(a3ftgPawnComponent_Present), typeof(a3ftgWeapon), typeof(a3ftgWanGod) }.Concat(typeof(a3ftgPawn).Assembly.GetTypes().Where(t => typeof(a3ftgProp).IsAssignableFrom(t)))) { var m = t.GetMethod("FixedUpdate", bf); if (m != null) P(m, nameof(Gate)); }
        P(AccessTools.Method(typeof(p2pWorldServerEventHub), "bkk"), nameof(NotInSession)); P(AccessTools.Method(typeof(p2pWorldServerEventHub), "bkm"), nameof(Inputs));
        P(AccessTools.Method(typeof(a3ftgPawnComponent_Prop), "cft"), nameof(DestroyProp)); P(AccessTools.Method(typeof(a3ftgPawnComponent_Prop), "cfr"), null, nameof(PropMade));
        P(AccessTools.Method(typeof(a3ftgWorldEventLogic), "cqs"), nameof(EventsPre));
        P(AccessTools.Method(typeof(p2pInputEventSender), "bic"), nameof(LocalInput)); P(AccessTools.Method(typeof(a3ftgPlayer), "bhv"), nameof(BothDead));
        P(AccessTools.Method(typeof(a3ftgGameState_Battle), "cuq"), nameof(NoRespawnRoutine)); P(AccessTools.Method(typeof(a3ftgPawn), "cbz"), nameof(SpawnFx));
        foreach (var n in new[] { "ddc", "ddd", "ddg" }) P(AccessTools.Method(typeof(a3ftgAudio), n), nameof(Fx.SoundPre), null, typeof(Fx));
        foreach (var n in new[] { "dbq", "dbr" }) P(AccessTools.Method(typeof(a3EffectPool), n), nameof(Fx.EffectPre), nameof(Fx.EffectPost), typeof(Fx));
        foreach (var t in typeof(a3ftgPawn).Assembly.GetTypes())
            foreach (var kind in new[] { "Collision", "Trigger" })
            {
                var en = t.GetMethod("On" + kind + "Enter2D", bf); var st = t.GetMethod("On" + kind + "Stay2D", bf); if (en == null && st == null) continue;
                enter[t.Name + kind[0]] = en; stay[t.Name + kind[0]] = st; var pre = kind == "Trigger" ? nameof(Trig) : nameof(Col); if (en != null) P(en, pre); if (st != null) P(st, pre);
            }
        P(AccessTools.Method(typeof(a3ftgProp_DeadPart), "Setup"), null, nameof(CorpsePose));
        if (Dev != "") DevInit();
    }
    // Body parts are cloned from the idle animation, which is at a different moment on each PC: give them a fixed start.
    static object Prot(a3ftgProp p, string n) { var pr = AccessTools.Property(typeof(a3ftgProp), n); return pr != null ? pr.GetValue(p, null) : AccessTools.Field(typeof(a3ftgProp), n).GetValue(p); }
    static void CorpsePose(a3ftgProp_DeadPart __instance)
    {
        if (Session.Cur == null) return; var c = (a3ftgProp_DeadPart.CreateDataStruct)Prot(__instance, "CreateData"); float y = c.btg == PawnPartType.Hat ? .83f : c.btg == PawnPartType.Head ? .44f : 0;
        var t = __instance.transform; t.position = ((a3ftgPawn)Prot(__instance, "Owner")).transform.position + new Vector3(y > 0 ? .088f : 0, y); t.rotation = Quaternion.identity;
    }
    static void EventsPre(List<WanGodEvent> a, List<PawnEvent> b) => Events.Apply(a, b);
    static bool Skip() => false;
    static bool FolderOk(ref int __result) { __result = 1; return false; }
    static bool Gate() => Sim.Running || Session.Cur == null;
    static bool NotInSession() => Session.Cur == null;
    static bool Inputs(ref PawnBufferedInput a, ref PawnBufferedInput b) { if (Session.Cur == null) return true; Session.Cur.Inputs(out a, out b); return false; }
    static bool LocalInput(Vector2 b, bool c, bool d, bool e, bool f) { if (Session.Cur == null) return true; if (a3ftgGame.Instance.IsPause) Session.Cur.Feed(Vector2.zero, false, false, false, false); else Session.Cur.Feed(b, c, d, e, f); return false; }
    static bool BothDead(ref bool __result) { if (Session.Cur == null || Sim.Running || Session.Cur.AllConfirmed) return true; __result = false; return false; }
    static IEnumerator Nothing() { yield break; }
    static bool NoRespawnRoutine(ref IEnumerator __result) { if (Session.Cur == null) return true; __result = Nothing(); return false; }
    static bool SpawnFx(a3ftgPawn __instance, bool a) { if (Session.Cur == null) return true; if (a) a3EffectPool.dbq("BornExplosion", __instance.transform.position, Quaternion.identity); return false; }
    static bool DestroyProp(a3ftgPawnComponent_Prop __instance, int a)
    {
        if (Session.Cur == null || !Sim.Running) return true; Bury(__instance, a); return false;
    }
    public static void Bury(a3ftgPawnComponent_Prop __instance, int a)
    {
        if (__instance.PropDic.TryGetValue(a, out var p)) { __instance.PropDic.Remove(a); p.gameObject.SetActive(false); Sim.Graveyard.Add(p); Fx.Died[p] = Session.Cur.StepFrame; }
    }
    // We decide Enter vs Stay from our own saved list, at most once per pair per frame, instead of trusting Unity's hidden one.
    static readonly Dictionary<string, MethodInfo> enter = new Dictionary<string, MethodInfo>(), stay = new Dictionary<string, MethodInfo>();
    static bool dispatching;
    static bool Col(MonoBehaviour __instance, Collision2D a) => Dispatch(__instance, a, Touch.Key(a.collider, a.otherCollider));
    static bool Trig(MonoBehaviour __instance, Collider2D a) => Dispatch(__instance, a, Touch.Key(__instance, a));
    static bool Dispatch(MonoBehaviour o, object arg, long k)
    {
        if (dispatching || !Sim.Running) return true;
        if (!Touch.Cur.Add(k)) return false;
        var t = o.GetType().Name + (arg is Collision2D ? 'C' : 'T'); var m = Touch.Prev.Contains(k) ? stay[t] : enter[t] ?? stay[t];
        if (m == null) return false;
        dispatching = true; try { m.Invoke(o, new[] { arg }); } catch (TargetInvocationException e) { Err("CB " + t + " " + e.InnerException); } finally { dispatching = false; }
        return false;
    }
    class Relay : MonoBehaviour
    {
        public MonoBehaviour T; public bool C;
        void OnTriggerEnter2D(Collider2D a) { if (!C && T) Dispatch(T, a, Touch.Key(T, a)); }
        void OnCollisionEnter2D(Collision2D a) { if (C && T) Dispatch(T, a, Touch.Key(a.collider, a.otherCollider)); }
    }
    static void PropMade(a3ftgProp __result)
    {
        if (Session.Cur == null) return;
        foreach (var c in "CT")
        {
            var t = __result.GetType().Name + c; if (!stay.TryGetValue(t, out var st) || st == null || enter[t] != null) continue;
            var r = __result.gameObject.AddComponent<Relay>(); r.T = __result; r.C = c == 'C';
        }
    }


    // Runs every fixed step, in every game state: notices battles starting and ending.
    static void Watch()
    {
        bool battle = false; try { battle = a3ftgGame.Instance.cub() && p2pNetEntityManager.Instance && p2pNetEntityManager.bin(); } catch (NullReferenceException) { }
        if (battle != wasBattle) { wasBattle = battle; if (battle) { Sim.Reset(); matches++; if (Dev != "") DevBattle(); else SteamLink.BattleStart(); } else if (Session.Cur != null) { DevReport(); Session.Cur.End(); Session.Cur = null; } }
    }
    static bool GameTick()
    {
        if (Session.Cur == null) return true;
        TimeScaleTree.MomentScale = 1; if (!Session.Cur.Started) TimeScaleTree.GeneralScale = 1; Sim.Active = true; if (firstTick < 0) firstTick = Time.realtimeSinceStartup;
        try { Session.Cur.Tick(); } catch (Exception e) { Err("TICK " + (e.InnerException ?? e)); if (Dev == "") UnityEngine.Debug.LogError(e); }
        if (!a3ftgGame.cug()) a3ftgMultiPlatformManager.bzr(); // the game's own messages and disconnect timeout
        return false;
    }
    void Update()
    {
        Session.Linger();
        if (Dev == "") { SteamLink.Update(); return; }
        try { if (a3ftgGame.Instance && !a3ftgGame.Instance.cub()) Eng.TimeScale(6); else Eng.TimeScale(1); } catch (NullReferenceException) { }
        try { if (!a3ftgBoot.SkipMenu) { a3ftgBoot.SkipMenu = true; a3ftgBoot.CurrentMenuIndex = MenuIndex.VersusFree; } a3ftgBoot.SplashComplete = true; } catch (NullReferenceException) { }
        try { PickTick(); } catch (Exception e) { Err("PICK " + e); }
        float t = Time.realtimeSinceStartup; if (firstTick < 0 ? t > 45 : t > firstTick + seconds) { if (Session.Cur == null) Err("no session"); DevReport(); Process.GetCurrentProcess().Kill(); }
    }

    // --- dev harness: RB_DEV=host|join, two instances on one PC with scripted players and a simulated bad connection
    static int I(string k, int d) => int.Parse(Env(k, d.ToString()));
    static void DevInit()
    {
        outFile = Env("RB_OUT", "rb.txt"); seconds = I("RB_SECONDS", 30); Sim.Seed = I("RB_SEED", 1);
        foreach (var m in typeof(Steamworks.SteamUserStats).GetMethods().Where(m => m.Name == "SetStat" || m.Name == "SetAchievement" || m.Name == "StoreStats" || m.Name == "IndicateAchievementProgress" || m.Name == "UploadLeaderboardScore" || m.Name == "UpdateAvgRateStat")) P(m, nameof(Skip));
        foreach (var m in typeof(PlayerPrefs).GetMethods().Where(m => m.Name.StartsWith("Set") || m.Name == "Save" || m.Name.StartsWith("Delete"))) P(m, nameof(Skip));
        P(AccessTools.Method(typeof(a3ftgPlayer), "bgo"), nameof(AutoSelect));
        File.WriteAllText(outFile + ".ready", "ok");
    }
    static void DevBattle()
    {
        Session.StopLinger(); bool host = Dev == "host"; int port = I("RB_PORT", 47800);
        for (int i = 0; i < 4; i++) { var p = p2pNetEntityManager.bio(i); UnityEngine.Random.InitState(Sim.Seed * 31 + i); p.Data = new a3ftgPawn.CreateData(i, p.Data.TypeId, p.Data.UseFirstSkin, p.Data.Level); p.RandomComp.cfz(); }
        int side = host ? 0 : 1; Session.Cur = new Session(new UdpTransport(port + side, port + 1 - side, I("RB_DELAY", 40), I("RB_JITTER", 10), I("RB_LOSS", 2)), host, side) { Seed = Sim.Seed, StartHp = I("RB_HP", 0), DumpTo = Env("RB_DUMP", null) == null ? null : outFile.Replace(".host.txt", "").Replace(".join.txt", "") + ".dump" };
        Session.Cur.Script = f => { var x = Sim.Input(f, side); return Inp.From(x.uu, x.uv, x.uw, x.ux, x.uy); };
    }
    static void AutoSelect(ref a3ftgPlayer.InputerType a) { a = a3ftgPlayer.InputerType.NoInputer; }
    static float lastPick; static readonly int[] picked = new int[2];
    static void PickTick()
    {
        if (!a3ftgGame.Instance || !a3ftgGame.Instance.cua()) { picked[0] = picked[1] = 0; return; }
        if (Time.realtimeSinceStartup - lastPick < .15f) return;
        for (int s = 0; s < 2; s++)
        {
            var pl = s == 0 ? a3ftgGame.PlayerLeft : a3ftgGame.PlayerRight;
            if (pl.CurrentState != a3ftgPlayer.State.PickSelect || picked[s] >= 2) continue;
            int n = a3ftgPrefabManager.Instance.PlayerPawnPackArr.Length, id = (Sim.Seed * 4 + 0 + s * 2 + picked[s]) % n;
            id = (id + matches * 4) % n;
            while (a3ftgMultiPlatformManager.bzo(id) != a3ftgPrefabManager.PawnPackState.YiNeiBao) id = (id + 1) % n;
            pl.bgm(id, picked[s]++, 0); lastPick = Time.realtimeSinceStartup; return;
        }
    }
    static void DevReport()
    {
        var s = Session.Cur; if (Dev == "" ) return;
        using (var w = new StreamWriter(outFile, true))
        {
            if (s != null)
            {
                var l = s.TickMs; l.Sort(); string q = l.Count == 0 ? "-" : $"median {l[l.Count / 2]:0.0} p95 {l[(int)(l.Count * .95)]:0.0} p99 {l[(int)(l.Count * .99)]:0.0} max {l[l.Count - 1]:0.0}";
                w.WriteLine($"{Dev} match={matches} started={s.Started} frames={s.F} ticks={l.Count} rtt={s.Rtt:0} rollbacks={s.Rollbacks} maxDepth={s.MaxDepth} resimmed={s.Resims} stalls={s.Stalls} skips={s.Skips} moments={s.Moments} spawns={s.Spawns} chars={string.Join(",", Enumerable.Range(0, 4).Select(i => { var p = p2pNetEntityManager.bio(i); return p ? p.Id.ToString() : "-"; }).ToArray())} corrections={s.Corrections} structural={s.Structural} eventFixes={s.EventFixes} lost={s.Lost} cutShort={s.CutShort} exceptions={errors} | tick ms {q} | save {s.SaveMs / Math.Max(1, s.SaveN):0.00} load {s.LoadMs / Math.Max(1, s.LoadN):0.00} step {s.StepMs / Math.Max(1, s.StepN):0.00}{s.Log}");
                File.WriteAllLines(outFile + ".final" + matches, s.Final.Select(k => k.Key + " " + k.Value).ToArray());
            }
            if (firstErr != "") w.WriteLine("errors:" + firstErr); firstErr = "";
        }
    }
}
