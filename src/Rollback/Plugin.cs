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

[BepInPlugin("wanba.rollback", "Wanba Rollback", "0.2.0")]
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
        // Custom stats
        P(AccessTools.Method(typeof(a3ftgPawnComponent_Numerical), "ces"), null, nameof(Stats.Made), typeof(Stats)); P(AccessTools.Method(typeof(a3ftgPawnComponent_Numerical), "cen"), nameof(Stats.UltGain), null, typeof(Stats)); P(AccessTools.Method(typeof(a3ftgPawn), "bll"), nameof(Stats.Hurt), null, typeof(Stats));
        foreach (var n in new[] { "cbm", "cbn", "cbo" }) P(AccessTools.Method(typeof(a3ftgPawn), n), nameof(Stats.ActPre), nameof(Stats.ActPost), typeof(Stats));
        // Two fighters per side
        P(AccessTools.Method(typeof(p2pNetEntityManager), "biu"), nameof(TeamRules.Living), null, typeof(TeamRules)); P(AccessTools.Method(typeof(p2pNetEntityManager), "bip"), nameof(TeamRules.Ends), null, typeof(TeamRules));
        foreach (var m in new MethodBase[] { AccessTools.Method(typeof(a3ftgBuff_Kick), "OnAwakeBuff"), AccessTools.Method(typeof(a3ftgProp_Food), "cja"), AccessTools.Method(typeof(a3ftgProp_KickJiaoAdvance), "Setup"), AccessTools.Method(typeof(a3ftgProp_LuoBoMine), "GeneralForwardOnce") }) P(m, nameof(TeamRules.AskPre), nameof(TeamRules.AskPost), typeof(TeamRules));
        // Custom rooms
        P(AccessTools.Method(typeof(a3ftgSteamWrapper), "OnLobbyEnter"), nameof(Room.NotOurs), null, typeof(Room)); P(AccessTools.Method(typeof(a3ftgSteamWrapper), "cox"), nameof(Room.NotOursChat), null, typeof(Room)); P(AccessTools.Method(typeof(a3ftgSteamWrapper), "coy"), nameof(Room.Invited), null, typeof(Room));
        P(AccessTools.Method(typeof(a3ftgMultiPlatformManager), "byg"), nameof(Room.ColdInvite), null, typeof(Room)); P(AccessTools.Method(typeof(a3ftgGameState_Menu), "bo"), nameof(Room.MenuPre), null, typeof(Room)); P(AccessTools.Method(typeof(a3ftgGameState_Menu), "Update"), nameof(MenuFree));
        P(AccessTools.Method(typeof(p2pNetEntityManager), "bih"), nameof(Room.Setup), null, typeof(Room)); P(AccessTools.Method(typeof(a3ftgPlayer), "bgo"), nameof(AutoSelect)); P(AccessTools.Method(typeof(a3ftgPlayer), "bhm"), nameof(MyDevice));
        if (Dev != "") DevInit();
    }
    // Body parts are cloned from the idle animation, which is at a different moment on each PC: give them a fixed start.
    static object Prot(a3ftgProp p, string n) { var pr = AccessTools.Property(typeof(a3ftgProp), n); return pr != null ? pr.GetValue(p, null) : AccessTools.Field(typeof(a3ftgProp), n).GetValue(p); }
    static void CorpsePose(a3ftgProp_DeadPart __instance)
    {
        if (Session.Cur == null) return; var c = (a3ftgProp_DeadPart.CreateDataStruct)Prot(__instance, "CreateData"); float y = c.btg == PawnPartType.Hat ? .83f : c.btg == PawnPartType.Head ? .44f : 0;
        var t = __instance.transform; t.position = ((a3ftgPawn)Prot(__instance, "Owner")).transform.position + new Vector3(y > 0 ? .088f : 0, y); t.rotation = Quaternion.identity;
    }
    static bool MenuFree() => !Room.Open;
    static void AutoSelect(ref a3ftgPlayer.InputerType a) { if (Room.Playing != null || Dev != "") a = a3ftgPlayer.InputerType.NoInputer; }
    static void MyDevice(a3ftgPlayer __instance, ref a3ftgPlayer.InputerType a, ref a3ftgInputDevice b)
    {
        if (Room.Playing == null) return; bool mine = (__instance.Team == a3ftgPlayer.TeamType.Left ? 0 : 1) == (Room.Playing.Teams ? Room.Me / 2 : Room.Me);
        a = mine ? a3ftgPlayer.InputerType.Hands : a3ftgPlayer.InputerType.NoInputer; b = mine ? a3ftgInputDeviceManager.Device0 : null;
    }
    void OnGUI() { try { TeamRules.Bars(); if (Dev == "" || Dev == "ui") Room.Draw(); } catch (Exception e) { Err("GUI " + e); } }
    static readonly HashSet<string> seenErr = new HashSet<string>();
    public static void StepError(Exception e)
    {
        var t = e.ToString(); if (!seenErr.Add(t.Substring(0, Math.Min(300, t.Length)))) { errors++; return; } string who = ""; if (Dev != "") for (int i = 0; i < 4; i++) { var p = p2pNetEntityManager.bio(i); who += " P" + i + "(" + p.Id + " " + p.CurrentGameState + " machine " + (p.GetComponentInChildren<a3ftgSzMachine>(true) ? p.GetComponentInChildren<a3ftgSzMachine>(true).gameObject.activeInHierarchy.ToString() : "none") + " buffs " + string.Join(",", p.BuffComp.BuffDic.Keys.Select(k => ((BuffType)k).ToString()).ToArray()) + ")"; }
        Err("STEP f" + Session.Cur.F + (Session.Cur.Replaying ? " replay" : "") + who + " " + t); UnityEngine.Debug.LogError(e);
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
        var by = Stats.By; Stats.By = Stats.OwnerOf(o); dispatching = true; try { m.Invoke(o, new[] { arg }); } catch (TargetInvocationException e) { Err("CB " + t + " " + e.InnerException); } finally { dispatching = false; Stats.By = by; }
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
        if (battle != wasBattle) { wasBattle = battle; if (battle) { Sim.Reset(); matches++; TeamRules.Reset(); if (Dev != "" && Dev != "ui") DevBattle(); else if (Room.Playing != null) { Session.StopLinger(); Session.Cur = Room.SteamSession(); UnityEngine.Debug.Log("[Rollback] custom room match, seat " + Room.Me); } else SteamLink.BattleStart(); } else if (Session.Cur != null) { var c = Session.Cur; try { DevReport(); } catch (Exception e) { Err("REPORT " + e); } finally { Session.Cur = null; } Session.Close(c); } }
    }
    static bool fast;
    static bool GameTick()
    {
        if (Session.Cur == null) return true;
        TimeScaleTree.MomentScale = 1; if (!Session.Cur.Started) TimeScaleTree.GeneralScale = 1; Sim.Active = true; if (firstTick < 0) firstTick = Time.realtimeSinceStartup;
        try { Session.Cur.Tick(); } catch (Exception e) { Err("TICK " + (e.InnerException ?? e)); if (Dev == "") UnityEngine.Debug.LogError(e); }
        if (Session.Cur.Failed) { Room.Abort("The connection to the host was lost."); return false; }
        if (!a3ftgGame.cug()) a3ftgMultiPlatformManager.bzr(); // the game's own messages and disconnect timeout
        return false;
    }
    void Update()
    {
        Session.Linger(); TeamRules.Hud();
        try { if (Room.Playing != null) { PickTick(); if (Dev == "" || Dev == "ui") Eng.TimeScale(a3ftgGame.Instance && !a3ftgGame.Instance.cub() ? 4 : 1); fast = true; } else if (fast) { fast = false; Eng.TimeScale(1); } } catch (NullReferenceException) { }
        if (Dev == "ui") { UiTest(); return; }
        if (Dev == "") { SteamLink.Update(); Room.Update(); return; }
        try { if (a3ftgGame.Instance && !a3ftgGame.Instance.cub()) Eng.TimeScale(6); else Eng.TimeScale(1); } catch (NullReferenceException) { }
        try { if (Dev != "ui" && Room.Playing == null && a3ftgGame.Instance && a3ftgPrefabManager.Instance) Room.Launch(DevCfg(), DevMe); a3ftgBoot.SplashComplete = true; } catch (NullReferenceException) { }
        var qt = Env("RB_QUIT", "").Split(':'); if (qt.Length == 2 && qt[0] == DevMe.ToString() && firstTick > 0 && Time.realtimeSinceStartup > firstTick + int.Parse(qt[1])) { DevReport(); Process.GetCurrentProcess().Kill(); } // a player whose PC dies
        float t = Time.realtimeSinceStartup; if (firstTick < 0 ? t > 45 : t > firstTick + seconds) { if (Session.Cur == null) Err("no session"); DevReport(); Process.GetCurrentProcess().Kill(); }
    }

    // --- dev harness: RB_DEV=host|join, two instances on one PC with scripted players and a simulated bad connection
    static int I(string k, int d) => int.Parse(Env(k, d.ToString()));
    static void DevInit()
    {
        outFile = Env("RB_OUT", "rb.txt"); seconds = I("RB_SECONDS", 30); Sim.Seed = I("RB_SEED", 1);
        foreach (var m in typeof(Steamworks.SteamUserStats).GetMethods().Where(m => m.Name == "SetStat" || m.Name == "SetAchievement" || m.Name == "StoreStats" || m.Name == "IndicateAchievementProgress" || m.Name == "UploadLeaderboardScore" || m.Name == "UpdateAvgRateStat")) P(m, nameof(Skip));
        foreach (var m in typeof(PlayerPrefs).GetMethods().Where(m => m.Name.StartsWith("Set") || m.Name == "Save" || m.Name.StartsWith("Delete"))) P(m, nameof(Skip));
        File.WriteAllText(outFile + ".ready", "ok");
    }
    static int DevMe => I("RB_ME", Dev == "host" ? 0 : 1); static int rematch;
    // RB_STATS: one entry per player, separated by "/", see Stat.Write
    static MatchCfg DevCfg()
    {
        int n = a3ftgPrefabManager.Instance.PlayerPawnPackArr.Length; var c = new MatchCfg { Seed = Sim.Seed + 1000 * rematch, Teams = I("RB_PLAYERS", 2) == 4, Imba = I("RB_IMBA", 0) == 1 };
        for (int i = 0; i < 4; i++) { int id = (Sim.Seed * 4 + i + rematch * 4) % n; while (a3ftgMultiPlatformManager.bzo(id) != a3ftgPrefabManager.PawnPackState.YiNeiBao) id = (id + 1) % n; c.Chars[i] = id; }
        var st = Env("RB_STATS", "").Split('/'); for (int i = 0; i < 4 && i < st.Length; i++) c.S[i] = Stat.Read(st[i]); rematch++; return MatchCfg.Read(c.Write());
    }
    static void DevBattle()
    {
        Session.StopLinger(); int port = I("RB_PORT", 47800), me = DevMe;
        Session.Cur = Room.Connect(p => { int g = Math.Min(p, me) == 0 ? Math.Max(p, me) * 2 : 4 + 2 * (p + me - 1), w = me < p ? 0 : 1; return new UdpTransport(port + g + w, port + g + 1 - w, I("RB_DELAY", 40), I("RB_JITTER", 10), I("RB_LOSS", 2)); });
        Session.Cur.StartHp = I("RB_HP", 0); Session.Cur.DumpTo = Env("RB_DUMP", null) == null ? null : System.Text.RegularExpressions.Regex.Replace(outFile, @"\.(host|join\d?)\.txt$", "") + ".dump";
        Session.Cur.Script = f => { var x = Sim.Input(f, me); return Inp.From(x.uu, x.uv, x.uw, x.ux, x.uy); };
    }
    // RB_DEV=ui: a hidden Steam room, every window page drawn, then a match against empty seats and back to the menu.
    static int uiStep; static string uiLast; static float uiAt; static void Say(string t) => File.AppendAllText(outFile, Time.realtimeSinceStartup.ToString("0.0") + " " + t + "\n");
    static void UiTest()
    {
        a3ftgBoot.SplashComplete = true; Session.Patience = 6; Room.Update(); float t = Time.realtimeSinceStartup; bool menu = false; try { menu = a3ftgGame.Instance.ctx(); } catch (NullReferenceException) { }
        if (uiStep == 0 && menu) { Room.Open = true; Room.Create(true); uiStep = 1; uiAt = t; }
        else if (uiStep >= 1 && uiStep <= 4 && t > uiAt + 2) { Say("page " + uiStep + ": " + Room.DevInfo() + " glyph width " + Room.DevWidth); Room.DevPage(uiStep++); uiAt = t; }
        else if (uiStep == 5 && t > uiAt + 1) { Say("launch"); Room.DevGo(); uiStep = 6; uiAt = t; }
        else if (uiStep == 6 && Session.Cur != null && Session.Cur.Started && t > uiAt + 1) { uiAt = t; var h = a3ftgGame.PlayerRight.CurrentBattlePawn; var line = "in match, seat " + Room.Me + " alive " + string.Join("", Enumerable.Range(0, 4).Select(i => p2pNetEntityManager.bio(i).IsBattleAlive ? "1" : "0").ToArray()) + " cursors " + FindObjectsOfType<a3ftgPawnInputer_Hands>().Length + " hudRight " + (h ? h.InstanceId : -1); if (line != uiLast) Say(uiLast = line); }
        else if (uiStep == 6 && Room.Playing == null && menu && t > uiAt + 2) { Say("back at menu, window open " + Room.Open + ", " + Room.DevInfo()); Room.Leave(); Say("left: " + Room.DevInfo() + " exceptions " + errors + firstErr); Process.GetCurrentProcess().Kill(); }
        if (t > 100) { Say("timeout step " + uiStep + " " + Room.DevInfo() + firstErr); Room.Leave(); Process.GetCurrentProcess().Kill(); }
    }
    static float lastPick; static readonly int[] picked = new int[2];
    static void PickTick()
    {
        if (!a3ftgGame.Instance || !a3ftgGame.Instance.cua()) { picked[0] = picked[1] = 0; return; }
        if (Time.realtimeSinceStartup - lastPick < .15f) return;
        for (int s = 0; s < 2; s++)
        {
            var pl = s == 0 ? a3ftgGame.PlayerLeft : a3ftgGame.PlayerRight;
            if (pl.CurrentState != a3ftgPlayer.State.PickSelect || picked[s] >= 2) continue;
            int n = a3ftgPrefabManager.Instance.PlayerPawnPackArr.Length, id = s * 2 + picked[s];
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
                w.WriteLine($"{Dev} match={matches} started={s.Started} frames={s.F} ticks={l.Count} P{s.Me} rtt={s.Rtt:0} failed={s.Failed} broken={s.Broken} rollbacks={s.Rollbacks} maxDepth={s.MaxDepth} resimmed={s.Resims} stalls={s.Stalls} skips={s.Skips} moments={s.Moments} spawns={s.Spawns} stats={string.Join("|", Enumerable.Range(0, 4).Select(i => { var q = p2pNetEntityManager.bio(i); if (!q) return "-"; var c = q.NumericalComp; return c.CurrentHp + "/" + c.MaxHp + "," + c.MaxSt + "," + c.MpRecoverPerFrame + "," + c.WeaponRotateSpeedMultiplier.ToString("0.0") + (c.InfiniteMp ? "E" : "") + (c.InfiniteSt ? "S" : ""); }).ToArray())} hits={string.Join("|", Enumerable.Range(0, 4).Select(i => Stats.Raw[i] + ">" + Stats.Dealt[i]).ToArray())} at={string.Join("|", Enumerable.Range(0, 4).Select(i => { var q = p2pNetEntityManager.bio(i); return q ? q.transform.position.x.ToString("0.0") : "-"; }).ToArray())} chars={string.Join(",", Enumerable.Range(0, 4).Select(i => { var p = p2pNetEntityManager.bio(i); return p ? p.Id.ToString() : "-"; }).ToArray())} corrections={s.Corrections} structural={s.Structural} eventFixes={s.EventFixes} lost={s.Lost} cutShort={s.CutShort} exceptions={errors} | tick ms {q} | save {s.SaveMs / Math.Max(1, s.SaveN):0.00} load {s.LoadMs / Math.Max(1, s.LoadN):0.00} step {s.StepMs / Math.Max(1, s.StepN):0.00}{s.Log}");
                File.WriteAllLines(outFile + ".final" + matches, s.Final.Select(k => k.Key + " " + k.Value).ToArray());
            }
            if (firstErr != "") w.WriteLine("errors:" + firstErr); firstErr = "";
        }
    }
}
