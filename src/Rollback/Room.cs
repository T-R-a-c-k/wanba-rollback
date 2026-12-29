using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Steamworks;
using UnityEngine;

// Everything the PCs must agree on before a custom match.
class MatchCfg
{
    public int Seed; public bool Teams, Imba; public ulong[] Ids = new ulong[4]; public int[] Chars = new int[4]; public Stat[] S = { new Stat(), new Stat(), new Stat(), new Stat() }; public string[] Names = { "P1", "P2", "P3", "P4" };
    public int Players => Teams ? 4 : 2;
    public string Write() => string.Join(";", new[] { Seed.ToString(), Teams ? "1" : "0", Imba ? "1" : "0", string.Join(",", Ids.Select(i => i.ToString()).ToArray()), string.Join(",", Chars.Select(i => i.ToString()).ToArray()), string.Join("/", S.Select(s => s.Write()).ToArray()) });
    public static MatchCfg Read(string t)
    {
        var a = t.Split(';'); if (a.Length != 6) return null; var c = new MatchCfg { Seed = int.Parse(a[0]), Teams = a[1] == "1", Imba = a[2] == "1", Ids = a[3].Split(',').Select(ulong.Parse).ToArray(), Chars = a[4].Split(',').Select(int.Parse).ToArray(), S = a[5].Split('/').Select(Stat.Read).ToArray() };
        int n = a3ftgPrefabManager.Instance.PlayerPawnPackArr.Length; return c.Ids.Length == 4 && c.S.Length == 4 && c.Chars.Length == 4 && c.Chars.All(x => x >= 0 && x < n) ? c : null;
    }
}

// Private room for 1v1 or 2v2, made of a Steam friends lobby. Matches run on the game's local versus mode, so its own online code is not involved.
static class Room
{
    public static MatchCfg Playing; public static bool Open; public static int Me = -1; static bool started; static string note = "";
    static CSteamID id = CSteamID.Nil; static bool creating, joining; static CallResult<LobbyCreated_t> made; static Callback<LobbyDataUpdate_t> dataCb; static readonly HashSet<ulong> asking = new HashSet<ulong>(); static bool passOn;
    static string lastGo; static float next; static readonly int[] mine = { 0, 1 }; static bool ready; static int slotOpen = -1, pick = 0;
    static readonly System.Reflection.FieldInfo gameJoin = AccessTools.Field(typeof(a3ftgSteamWrapper), "bzj");
    static bool In => id != CSteamID.Nil; static ulong Self => SteamUser.GetSteamID().m_SteamID; static bool Host => In && SteamMatchmaking.GetLobbyOwner(id).m_SteamID == Self;
    static bool AtMenu { get { try { return a3ftgGame.Instance && a3ftgGame.Instance.ctx() && !a3ftgBoot.SkipMenu; } catch (NullReferenceException) { return false; } } }
    static string Get(string k) => SteamMatchmaking.GetLobbyData(id, k) ?? ""; static void Set(string k, string v) { if (Host && Get(k) != v) SteamMatchmaking.SetLobbyData(id, k, v); }
    static string Of(ulong who, string k) => SteamMatchmaking.GetLobbyMemberData(id, new CSteamID(who), k) ?? "";
    static List<ulong> Members() { var l = new List<ulong>(); int n = SteamMatchmaking.GetNumLobbyMembers(id); for (int i = 0; i < n; i++) l.Add(SteamMatchmaking.GetLobbyMemberByIndex(id, i).m_SteamID); return l; }
    static ulong[] Slots() { var r = new ulong[4]; var a = Get("slots").Split(','); for (int i = 0; i < 4 && i < a.Length; i++) ulong.TryParse(a[i], out r[i]); return r; }
    static bool Teams => Get("mode") != "1v1"; static int Seats => Teams ? 4 : 2;
    static string Name(ulong u) => u == Self ? SteamFriends.GetPersonaName() : SteamFriends.GetFriendPersonaName(new CSteamID(u));
    static int[] CharsOf(ulong u) { var a = Of(u, "chars").Split(','); return a.Length == 2 && int.TryParse(a[0], out int x) && int.TryParse(a[1], out int y) ? new[] { x, y } : new[] { 0, 0 }; }

    // --- patches on the game's Steam code: leave our lobbies to us and everything else to the game
    public static bool NotOurs(LobbyEnter_t a) { if (!joining && !creating && a.m_ulSteamIDLobby != id.m_SteamID) return true; Entered(a); return false; }
    public static bool NotOursChat(LobbyChatUpdate_t a) => a.m_ulSteamIDLobby != id.m_SteamID;
    public static bool Invited(GameLobbyJoinRequested_t a) { Ask(a.m_steamIDLobby); return false; }
    public static bool ColdInvite(ref bool __result, ref CSteamID a)
    {
        if (!a3ftgBoot.ctm("+connect_lobby", out var t) || !ulong.TryParse(t, out ulong l)) return true;
        a = CSteamID.Nil; __result = false; cold = l; return false;
    }
    static ulong cold;
    // An invite does not say what kind of room it is for, so look at the lobby first.
    static void Ask(CSteamID l) { if (l == id) return; asking.Add(l.m_SteamID); if (!SteamMatchmaking.RequestLobbyData(l)) { asking.Remove(l.m_SteamID); (gameJoin.GetValue(null) as Action<CSteamID>)?.Invoke(l); } }
    static void OnData(LobbyDataUpdate_t d)
    {
        if (!asking.Remove(d.m_ulSteamIDLobby)) return; var l = new CSteamID(d.m_ulSteamIDLobby); string v = SteamMatchmaking.GetLobbyData(l, "wanbarb");
        if (string.IsNullOrEmpty(v)) { (gameJoin.GetValue(null) as Action<CSteamID>)?.Invoke(l); return; }
        Open = true; if (v != Session.Version.ToString()) { note = "That room uses a different version of the mod."; return; }
        Leave(); joining = true; note = "Joining..."; SteamMatchmaking.JoinLobby(l);
    }
    static void Entered(LobbyEnter_t a)
    {
        bool c = creating; creating = joining = false; if (a.m_EChatRoomEnterResponse != 1) { note = "Could not join: the room is full or closed."; return; }
        id = new CSteamID(a.m_ulSteamIDLobby); note = ""; ready = false; lastGo = c ? "" : Get("go"); slotOpen = -1; Share(); if (Host) { Set("wanbarb", Session.Version.ToString()); if (Get("mode") == "") Set("mode", "2v2"); }
    }
    public static void Create(bool hidden)
    {
        if (creating || In) return; creating = true; note = "Creating room..."; made = made ?? CallResult<LobbyCreated_t>.Create(OnMade);
        made.Set(SteamMatchmaking.CreateLobby(hidden ? ELobbyType.k_ELobbyTypePrivate : ELobbyType.k_ELobbyTypeFriendsOnly, 4));
    }
    static void OnMade(LobbyCreated_t a, bool fail) { if (fail || a.m_eResult != EResult.k_EResultOK) { creating = false; note = "Steam could not create the room (" + a.m_eResult + ")."; } else { id = new CSteamID(a.m_ulSteamIDLobby); Set("wanbarb", Session.Version.ToString()); Set("mode", "2v2"); } }
    public static void Leave() { if (In) SteamMatchmaking.LeaveLobby(id); id = CSteamID.Nil; ready = false; }
    static void Share() { if (!In) return; SteamMatchmaking.SetLobbyMemberData(id, "v", Session.Version.ToString()); SteamMatchmaking.SetLobbyMemberData(id, "chars", mine[0] + "," + mine[1]); SteamMatchmaking.SetLobbyMemberData(id, "ready", ready ? "1" : "0"); }

    static string Missing()
    {
        var s = Slots().Take(Seats).ToArray(); if (s.Any(x => x == 0)) return "Waiting for players (" + s.Count(x => x != 0) + "/" + Seats + ")"; if (Members().Count > Seats) return "Too many players for this mode";
        foreach (var u in s) { if (Of(u, "v") != Session.Version.ToString()) return Name(u) + " has a different mod version"; if (u != Self && Of(u, "ready") != "1") return "Waiting for " + Name(u) + " to be ready"; } return null;
    }
    static void Go()
    {
        var c = new MatchCfg { Seed = new System.Random().Next(1, 1 << 24), Teams = Teams, Imba = Get("imba") == "1", Ids = Slots() }; for (int i = Seats; i < 4; i++) c.Ids[i] = 0;
        for (int i = 0; i < Seats; i++) { c.S[i] = Stat.Read(Get("s" + i)); var ch = CharsOf(c.Ids[i]); if (Teams) c.Chars[i] = ch[0]; else { c.Chars[i * 2] = ch[0]; c.Chars[i * 2 + 1] = ch[1]; } }
        Set("go", c.Write());
    }
    // Starts the agreed match on this PC. Also used by the test harness.
    public static void Launch(MatchCfg c, int me)
    {
        Playing = c; Me = me; started = false; Open = false; a3ftgBoot.CurrentMenuIndex = MenuIndex.VersusFree; a3ftgBoot.CurrentHardLevel = 0; a3ftgBoot.CurrentImbaLevel = c.Imba ? 1 : 0; a3ftgBoot.SkipMenu = true;
        if (a3ftgGame.Instance && a3ftgGame.Instance.ctx()) a3ftgGame.Instance.ShutDownThenRestart();
    }
    public static Session Connect(Func<int, ITransport> to)
    {
        started = true; int hostSeat = Playing.Ids[0] == 0 ? 0 : Math.Max(0, Array.IndexOf(Playing.Ids, hostId)); bool host = Me == hostSeat;
        var l = host ? Enumerable.Range(0, Playing.Players).Where(p => p != Me).Select(p => new Link { Who = p, Net = to(p) }).ToArray() : new[] { new Link { Who = hostSeat, Net = to(hostSeat) } };
        var x = new Session(l, host, Me, Playing.Players) { Room = true, Seed = Playing.Seed }; if (!host) for (int p = 0; p < Playing.Players; p++) if (p != Me && p != hostSeat) x.Direct[p] = to(p); return x;
    }
    static ulong hostId;
    public static Session SteamSession() => Connect(p => new SteamTransport(Playing.Ids[p]));
    // The match (or its loading) is over: back to the menu, with the room still open.
    public static void MenuPre() { if (Playing == null || !started && a3ftgBoot.SkipMenu) return; Finish(); }
    static void Finish() { bool was = started; Playing = null; Me = -1; started = false; a3ftgBoot.SkipMenu = false; a3ftgBoot.CurrentImbaLevel = 0; if (In) { Open = true; ready = false; Share(); if (was) note = why; why = ""; } }
    static string why = "";
    public static void Abort(string m) { why = m; Debug.Log("[Rollback] " + m); a3ftgBoot.SkipMenu = false; a3ftgGame.Instance.ShutDownThenRestart(); }
    public static void Setup(BattleSetupMessage a)
    {
        var c = Playing; if (c == null) return; var d = new a3ftgPawn.CreateData[4];
        for (int i = 0; i < 4; i++) { bool twin = Enumerable.Range(0, i).Count(k => c.Chars[k] == c.Chars[i]) % 2 == 0; UnityEngine.Random.InitState(c.Seed * 31 + i); d[i] = new a3ftgPawn.CreateData(i, c.Chars[i], twin, 0); }
        a.cbt = d[0]; a.cbu = d[1]; a.cbv = d[2]; a.cbw = d[3];
    }

    static bool steam;
    public static void Update()
    {
        if (!steam) { if (!SteamManager.Initialized) return; steam = true; dataCb = Callback<LobbyDataUpdate_t>.Create(OnData); }
        if (cold != 0 && AtMenu) { var l = cold; cold = 0; Ask(new CSteamID(l)); }
        if (AtMenu && Input.GetKeyDown(KeyCode.F8)) Open = !Open; if (Open && AtMenu) { Cursor.visible = true; }
        if (!In || Time.realtimeSinceStartup < next) return; next = Time.realtimeSinceStartup + .25f; var m = Members(); if (m.Count == 0 && !creating) { Leave(); note = "The room was closed."; return; }
        hostId = Playing == null ? SteamMatchmaking.GetLobbyOwner(id).m_SteamID : hostId;
        if (Host)
        {
            var s = Slots(); for (int i = 0; i < 4; i++) if (!m.Contains(s[i])) s[i] = 0; foreach (var u in m) if (!s.Contains(u)) { int f = Array.IndexOf(s, 0ul); if (f >= 0) s[f] = u; }
            if (!Teams) for (int i = 2; i < 4; i++) { int f = Array.IndexOf(s, 0ul, 0, 2); if (s[i] != 0 && f >= 0) { s[f] = s[i]; s[i] = 0; } }
            Set("slots", string.Join(",", s.Select(x => x.ToString()).ToArray()));
        }
        string go = Get("go"); if (go == lastGo || go == "" || Playing != null) return; lastGo = go; if (!AtMenu) return;
        var c = MatchCfg.Read(go); int me = c == null ? -1 : Array.IndexOf(c.Ids, Self); if (me < 0) return; for (int i = 0; i < c.Players; i++) c.Names[i] = Name(c.Ids[i]); Launch(c, me);
    }

    // --- window
    static readonly Color dim = new Color(.72f, .72f, .76f); static float k; static Rect R(float x, float y, float w, float h) => new Rect(ox + x * k, oy + y * k, w * k, h * k); static float ox, oy;
    static string Char(int i) => a3ftgPrefabManager.Instance.chj(i);
    public static void Draw()
    {
        if (!AtMenu) return; DevWidth = Ui.Width("Rollback room"); k = Screen.height / 720f; ox = oy = 0;
        if (!Open) { Ui.Text(new Rect(14 * k, Screen.height - 34 * k, 500 * k, 26 * k), "F8: Rollback room (1v1, 2v2, custom stats)", 15, Color.white); return; }
        const float W = 940, H = 600; ox = (Screen.width - W * k) / 2; oy = (Screen.height - H * k) / 2; Ui.Fill(R(0, 0, W, H), new Color(.09f, .09f, .12f, .97f)); Ui.Text(R(24, 14, 500, 30), "Rollback room", 22, Color.white);
        if (Ui.Button(R(W - 104, 16, 80, 28), "Close")) Open = false; if (note != "") Ui.Text(R(24, H - 34, W - 48, 22), note, 14, new Color(1, .75f, .4f));
        if (!steam) { Ui.Text(R(24, 70, 700, 24), "Steam is not running.", 16, dim); return; }
        if (!In)
        {
            Ui.Text(R(24, 64, 880, 24), "Create a room and invite friends, or accept a friend's Steam invite. Everyone needs this mod.", 15, dim);
            if (Ui.Button(R(24, 104, 200, 40), "Create room", !creating && !joining)) Create(false); return;
        }
        bool host = Host; var s = Slots();
        if (Ui.Button(R(220, 16, 70, 28), "1v1", host, !Teams)) Set("mode", "1v1"); if (Ui.Button(R(296, 16, 70, 28), "2v2", host, Teams)) Set("mode", "2v2");
        if (Ui.Button(R(380, 16, 170, 28), "Imba fighters: " + (Get("imba") == "1" ? "on" : "off"), host, Get("imba") == "1")) Set("imba", Get("imba") == "1" ? "0" : "1");
        if (Ui.Button(R(564, 16, 120, 28), "Invite friends")) SteamFriends.ActivateGameOverlayInviteDialog(id); if (Ui.Button(R(690, 16, 130, 28), "Leave room")) { Leave(); return; }
        for (int i = 0; i < Seats; i++)
        {
            float y = 62 + i * 40; int side = Teams ? i / 2 : i; Ui.Fill(R(24, y, W - 48, 36), side == 0 ? new Color(.35f, .13f, .12f) : new Color(.12f, .19f, .36f)); Ui.Text(R(34, y, 70, 36), side == 0 ? "LEFT" : "RIGHT", 14, dim);
            var u = s[i]; if (u == 0) Ui.Text(R(104, y, 300, 36), "empty", 15, dim);
            else { var c = CharsOf(u); Ui.Text(R(104, y, 230, 36), Name(u), 16, u == Self ? new Color(1, .95f, .4f) : Color.white); Ui.Text(R(340, y, 230, 36), Teams ? Char(c[0]) : Char(c[0]) + ", then " + Char(c[1]), 15, Color.white); Ui.Text(R(574, y, 80, 36), u == hostId ? "host" : Of(u, "ready") == "1" ? "ready" : "not ready", 14, dim); }
            var st = Stat.Read(Get("s" + i)); if (Ui.Button(R(664, y + 5, 130, 26), st.Plain ? "Stats: normal" : "Stats: custom", true, slotOpen == i)) slotOpen = slotOpen == i ? -1 : i;
            if (host && u != 0 && Ui.Button(R(804, y + 5, 100, 26), "Move")) { int j = (i + 1) % Seats; s[i] = s[j]; s[j] = u; Set("slots", string.Join(",", s.Select(x => x.ToString()).ToArray())); }
        }
        float top = 62 + Seats * 40 + 12;
        if (slotOpen >= 0 && slotOpen < Seats) StatPanel(slotOpen, top, host); else CharPanel(top);
        string miss = Missing(); bool r = ready;
        if (host) { if (Ui.Button(R(W - 224, H - 84, 200, 42), "Start match", miss == null, true)) { note = ""; Go(); } Ui.Text(R(24, H - 78, 640, 28), miss ?? "Everyone is ready.", 16, dim); }
        else { if (Ui.Button(R(W - 224, H - 84, 200, 42), ready ? "Ready (click to undo)" : "Ready", true, ready)) { ready = !r; Share(); } Ui.Text(R(24, H - 78, 640, 28), miss ?? "Waiting for the host to start.", 16, dim); }
    }
    static void CharPanel(float y)
    {
        if (Teams) pick = 0; Ui.Text(R(24, y, 200, 24), Teams ? "Your fighter" : "Your fighters:", 15, dim);
        if (!Teams) for (int f = 0; f < 2; f++) if (Ui.Button(R(150 + f * 160, y, 150, 24), (f == 0 ? "1st: " : "2nd: ") + Char(mine[f]), true, pick == f)) pick = f;
        int n = a3ftgPrefabManager.Instance.PlayerPawnPackArr.Length;
        for (int i = 0; i < n; i++) { bool own = a3ftgMultiPlatformManager.bzo(i) == a3ftgPrefabManager.PawnPackState.YiNeiBao; if (Ui.Button(R(24 + i % 8 * 112, y + 30 + i / 8 * 30, 106, 26), Char(i), own, mine[pick] == i)) { mine[pick] = i; if (!Teams) pick ^= 1; Share(); } }
    }
    static void StatPanel(int i, float y, bool host)
    {
        var st = Stat.Read(Get("s" + i)); bool ch = false; Ui.Text(R(24, y, 700, 24), "Stats for this seat" + (host ? "" : " (only the host can change them)"), 15, dim);
        for (int j = 0; j < 6; j++)
        {
            float x = 24 + j % 2 * 450, yy = y + 32 + j / 2 * 36; Ui.Text(R(x, yy, 130, 28), Stat.Names[j], 15, Color.white); int d = 0; if (Ui.Button(R(x + 130, yy, 46, 28), "-50", host)) d = -50; if (Ui.Button(R(x + 180, yy, 46, 28), "-10", host)) d = -10;
            Ui.Text(R(x + 230, yy, 70, 28), st.V[j] + "%", 16, st.V[j] == 100 ? Color.white : new Color(1, .75f, .4f), true); if (Ui.Button(R(x + 304, yy, 46, 28), "+10", host)) d = 10; if (Ui.Button(R(x + 354, yy, 46, 28), "+50", host)) d = 50;
            if (d != 0) { st.V[j] = Mathf.Clamp(st.V[j] + d, Stat.Min[j], Stat.Max[j]); ch = true; }
        }
        if (Ui.Button(R(24, y + 146, 220, 28), "Endless energy: " + (st.FreeEnergy ? "on" : "off"), host, st.FreeEnergy)) { st.FreeEnergy = !st.FreeEnergy; ch = true; }
        if (Ui.Button(R(254, y + 146, 220, 28), "Endless stamina: " + (st.FreeStamina ? "on" : "off"), host, st.FreeStamina)) { st.FreeStamina = !st.FreeStamina; ch = true; }
        if (Ui.Button(R(484, y + 146, 160, 28), "Reset", host)) { st = new Stat(); ch = true; } if (ch) Set("s" + i, st.Write());
    }
    public static float DevWidth;
    public static void DevPage(int i) { if (i == 1) Set("mode", "1v1"); if (i == 2) { Set("mode", "2v2"); slotOpen = 1; Set("s0", "200,100,100,100,100,100,0"); } if (i == 3) slotOpen = -1; }
    public static void DevGo() { var c = new MatchCfg { Seed = 77, Teams = true, Ids = new ulong[] { 1, Self, 2, 3 }, Chars = new[] { 3, 3, 9, 12 } }; c.Ids[0] = Self; c.Ids[1] = 1; c.S[0] = Stat.Read(Get("s0")); Set("go", c.Write()); }
    public static string DevInfo() => "room id " + (In ? "ok" : "none") + " host " + (In && Host) + " members " + (In ? Members().Count : 0) + " mode '" + (In ? Get("mode") : "") + "' slot0Self " + (In && Slots()[0] == Self) + " missing '" + (In ? Missing() : "") + "' note '" + note + "'";
}
