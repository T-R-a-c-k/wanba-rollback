using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

// Per-player handicaps for custom rooms. Every PC applies the same numbers when a fighter is created.
class Stat
{
    public static readonly string[] Names = { "Health", "Damage", "Weapon speed", "Stamina", "Energy regen", "Ultimate gain" };
    public static readonly int[] Min = { 10, 10, 50, 25, 0, 0 }, Max = { 500, 500, 200, 400, 1000, 1000 };
    public readonly int[] V = { 100, 100, 100, 100, 100, 100 }; public bool FreeEnergy, FreeStamina;
    public bool Plain => V.All(v => v == 100) && !FreeEnergy && !FreeStamina;
    public string Write() => string.Join(",", V.Select(v => v.ToString()).ToArray()) + "," + ((FreeEnergy ? 1 : 0) + (FreeStamina ? 2 : 0));
    public static Stat Read(string t)
    {
        var s = new Stat(); var a = (t ?? "").Split(','); if (a.Length != 7) return s;
        for (int i = 0; i < 6; i++) if (int.TryParse(a[i], out int v)) s.V[i] = Mathf.Clamp(v, Min[i], Max[i]);
        if (int.TryParse(a[6], out int f)) { s.FreeEnergy = (f & 1) != 0; s.FreeStamina = (f & 2) != 0; } return s;
    }
}

static class Stats
{
    public static readonly long[] Raw = new long[4], Dealt = new long[4]; // for test reports
    public static a3ftgPawn By; // whose weapon, projectile or skill is acting right now
    static readonly System.Reflection.FieldInfo pawnOf = AccessTools.Field(typeof(a3ftgPawnComponent_Numerical), "bmo");
    static Stat Of(a3ftgPawn p) { var c = Room.Playing; if (c == null || !p) return null; return c.S[c.Teams ? p.InstanceId : p.InstanceId / 2]; }
    public static uint Hash() { uint h = 1; var c = Room.Playing; if (c != null) foreach (char x in c.Write()) h = Sim.H(h * 31 + x); return h; }
    static int Mul(int v, int pct) => (int)((long)v * pct / 100);

    public static void Made(a3ftgPawnComponent_Numerical __instance)
    {
        var n = __instance; var s = Of((a3ftgPawn)pawnOf.GetValue(n)); if (s == null || s.Plain) return;
        n.CurrentHp = n.MaxHp = Math.Max(1, Mul(n.MaxHp, s.V[0])); n.WeaponRotateSpeedMultiplier *= s.V[2] / 100f; n.CurrentSt = n.MaxSt = Math.Max(1, Mul(n.MaxSt, s.V[3]));
        n.MpRecoverPerFrame = Mul(n.MpRecoverPerFrame, s.V[4]); n.Hp2MpIncrease *= s.V[4] / 100f;
        if (s.FreeEnergy) { n.InfiniteMp = true; n.CurrentMp = n.MpTiers.Sum(); }
    }
    // Some skills switch endless stamina off again when they end.
    public static void BeforeStep() { By = null; for (int i = 0; i < 4; i++) { var p = p2pNetEntityManager.bio(i); var s = Of(p); if (s == null) return; if (s.FreeStamina) p.NumericalComp.InfiniteSt = true; if (s.FreeEnergy) p.NumericalComp.InfiniteMp = true; } }
    public static void UltGain(a3ftgPawnComponent_Numerical __instance, ref int a) { if (a <= 0 || Room.Playing == null) return; var s = Of((a3ftgPawn)pawnOf.GetValue(__instance)); if (s != null) a = Mul(a, s.V[5]); }
    public static void Hurt(a3ftgPawn __instance, ChangeType a, ref int b)
    {
        if (By == null || By == __instance || Room.Playing == null || b <= 0) return; if (a > ChangeType.PunchThroughHurt && a != ChangeType.EatBad) return;
        int i = By.InstanceId; Raw[i] += b; b = Math.Max(1, Mul(b, Of(By).V[1])); Dealt[i] += b;
    }
    // Who is acting: set around a fighter's own update, and around a collision of their weapon or projectile.
    public static void ActPre(a3ftgPawn __instance, ref a3ftgPawn __state) { __state = By; By = __instance; }
    public static void ActPost(a3ftgPawn __state) { By = __state; }
    
    public static a3ftgPawn OwnerOf(MonoBehaviour o)
    {
        if (o is a3ftgWeapon w) return w.ConnectPawn; if (o is a3ftgPawn q) return q; if (o is a3ftgProp p) return p.GetOwner();
        var pp = o.GetComponentInParent<a3ftgProp>(); return pp ? OwnerOf(pp) : null;
    }
}
