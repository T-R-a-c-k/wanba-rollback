using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// The game assumes one fighter per side. These are the places where that matters with two.
static class TeamRules
{
    static bool On => Session.Cur != null && Session.Cur.Teams;
    static a3ftgPawn P(int i) => p2pNetEntityManager.bio(i);
    static float Dist(Vector2 a, Vector2 b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);

    public static void Activate() { P(1).cbl(false); P(3).cbl(false); }
    public static Vector3 Offset(a3ftgPawn p) => On && p.InstanceId % 2 == 1 ? new Vector3(p.LeftOrRight ? Gap : -Gap, 0) : Vector3.zero;
    public const float Gap = 2.2f;

    // Skills and facing aim at one rival: the nearest living enemy, switching only when another is clearly closer.
    public static void BeforeStep()
    {
        for (int i = 0; i < 4; i++)
        {
            var p = P(i); a3ftgPawn best = null; float bd = 0; Vector2 at = p.transform.position; int e = i < 2 ? 2 : 0;
            for (int k = e; k < e + 2; k++) { var q = P(k); if (!q.IsBattleAlive) continue; float d = Dist(at, q.transform.position) - (q == p.RivalPawn ? .75f : 0); if (!best || d < bd) { best = q; bd = d; } }
            if (best) p.RivalPawn = best; else if (!p.RivalPawn) p.RivalPawn = P(e);
        }
        var g = p2pNetEntityManager.biv(); Vector2 mid = g.transform.position; g.P1Pawn = Far(0, mid); g.P2Pawn = Far(2, mid); // the shrinking ring hits whoever is furthest out
    }
    static a3ftgPawn Far(int e, Vector2 c)
    {
        var a = P(e); var b = P(e + 1); if (!a.IsBattleAlive) return b.IsBattleAlive ? b : a; if (!b.IsBattleAlive) return a;
        return ((Vector2)a.transform.position - c).sqrMagnitude >= ((Vector2)b.transform.position - c).sqrMagnitude ? a : b;
    }

    // "The living fighter of a side" becomes the one nearest to whatever is asking.
    static Vector2? near;
    public static void AskPre(object __instance, ref Vector2? __state) { __state = near; if (!On) return; var o = __instance is a3ftgBuff b ? (a3ftgPawn)BuffOwner(b) : null; near = o ? o.transform.position : ((MonoBehaviour)__instance).transform.position; }
    public static void AskPost(Vector2? __state) { near = __state; }
    static object BuffOwner(a3ftgBuff b) { var p = AccessTools.Property(typeof(a3ftgBuff), "Owner"); return p != null ? p.GetValue(b, null) : AccessTools.Field(typeof(a3ftgBuff), "Owner").GetValue(b); }
    public static bool Living(bool a, ref a3ftgPawn __result)
    {
        if (!On || near == null) return true; int e = a ? 0 : 2; var x = P(e); var y = P(e + 1); if (!x.IsBattleAlive || !y.IsBattleAlive) return true;
        __result = Dist(x.transform.position, near.Value) <= Dist(y.transform.position, near.Value) ? x : y; return false;
    }
    // The camera frames the outermost living fighters.
    public static bool Ends(ref a3ftgPawn a, ref a3ftgPawn b)
    {
        if (!On || !p2pNetEntityManager.Instance || !p2pNetEntityManager.bin()) return true; a = b = null; bool l = false, r = false;
        for (int i = 0; i < 4; i++)
        {
            var p = P(i); if (!p.IsBattleAlive) continue; if (i < 2) l = true; else r = true; float x = p.transform.position.x;
            if (!a || x < a.transform.position.x) a = p; if (!b || x > b.transform.position.x) b = p;
        }
        if (!l || !r) a = b = null; return false;
    }

    // --- display only
    static readonly System.Reflection.FieldInfo cur = AccessTools.Field(typeof(a3ftgPlayer), "_currentBattlePawn"), cp = AccessTools.Field(typeof(a3ftgPlayer), "_currentPawnPack"), op = AccessTools.Field(typeof(a3ftgPlayer), "_otherPawnPack"), p0 = AccessTools.Field(typeof(a3ftgPlayer), "_battlePawnPack0"), p1 = AccessTools.Field(typeof(a3ftgPlayer), "_battlePawnPack1");
    static readonly System.Reflection.MethodInfo sizes = AccessTools.Method(typeof(a3ftgPlayer), "bhq"), last = AccessTools.Method(typeof(a3ftgPlayer), "bhr");
    static readonly System.Reflection.FieldInfo hands = AccessTools.Field(typeof(a3ftgPlayer), "PawnInputerHands"); static bool gave;
    public static void Reset() { gave = false; }
    public static void Hud()
    {
        if (!On || !Session.Cur.Started) return; int me = Session.Cur.Me;
        for (int s = 0; s < 2; s++)
        {
            var pl = s == 0 ? a3ftgGame.PlayerLeft : a3ftgGame.PlayerRight; int want = me / 2 == s ? me : s * 2; if (!P(want).IsBattleAlive && P(want ^ 1).IsBattleAlive) want ^= 1;
            if ((a3ftgPawn)cur.GetValue(pl) != P(want))
            {
                bool first = want % 2 == 0; cur.SetValue(pl, P(want)); cp.SetValue(pl, (first ? p0 : p1).GetValue(pl)); op.SetValue(pl, (first ? p1 : p0).GetValue(pl));
                last.Invoke(pl, null); a3ftgGame.Instance.BattleView.cwq(pl.Team).Icon.bri(first ? 0 : 1); sizes.Invoke(pl, null);
            }
            if (!gave && me / 2 == s && me % 2 == 1 && hands.GetValue(pl) is a3ftgPawnInputer_Hands h && h) h.cgo(P(me)); // aim cursor on my own fighter
        }
        gave = true;
    }
    static Camera cam;
    public static void Bars()
    {
        if (!On || !Session.Cur.Started || a3ftgMomentDirector.Instance.InMoment || Event.current.type != EventType.Repaint) return;
        if (!a3ftgBattleCamera.Instance || !P(0) || !P(1) || !P(2) || !P(3)) return; if (!cam) cam = a3ftgBattleCamera.Instance.transform.Find("MainCamera").GetComponent<Camera>(); float k = Screen.height / 720f;
        for (int i = 0; i < 4; i++)
        {
            var p = P(i); if (!p.IsBattleAlive) continue; var v = cam.WorldToScreenPoint((Vector2)p.transform.position + Vector2.up * 1.75f); float x = v.x, y = Screen.height - v.y, w = 74 * k; bool me = i == Session.Cur.Me;
            string n = Room.Playing != null ? Room.Playing.Names[i] : "P" + (i + 1); Ui.Text(new Rect(x - 100 * k, y - 21 * k, 200 * k, 18 * k), me ? "\u25bc " + n : n, 13, me ? new Color(1, .95f, .4f) : Color.white, true);
            Ui.Fill(new Rect(x - w / 2 - 1, y - 1, w + 2, 8 * k + 2), new Color(0, 0, 0, .75f)); Ui.Fill(new Rect(x - w / 2, y, w * Mathf.Clamp01(p.CurrentHp01), 5 * k), i < 2 ? new Color(.95f, .35f, .3f) : new Color(.35f, .6f, 1f));
            Ui.Fill(new Rect(x - w / 2, y + 5 * k, w * p.CurrentUlt01, 3 * k), new Color(1, .8f, .2f));
        }
    }
}
