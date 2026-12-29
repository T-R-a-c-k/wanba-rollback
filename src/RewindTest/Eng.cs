extern alias shim;
using UnityEngine;
using SR = shim::UnityEngine.Rigidbody2D;
static class Eng
{
    public static bool Sim(this Rigidbody2D r) => SR.get_simulated(r);
    public static float Grav(this Rigidbody2D r) => SR.get_gravityScale(r);
    public static bool Freeze(this Rigidbody2D r) => SR.get_freezeRotation(r);
    public static void NeverSleep(this Rigidbody2D r) => SR.set_sleepMode(r, 0);
    public static Vector2 Off(this Collider2D c) { shim::UnityEngine.Collider2D.get_offset_Injected(c, out var v); return v; }
    public static Vector2 Size(this CapsuleCollider2D c) { shim::UnityEngine.CapsuleCollider2D.get_size_Injected(c, out var v); return v; }
    public static void Sync() => shim::UnityEngine.Physics2D.SyncTransforms();
    public static void TimeScale(float v) => shim::UnityEngine.Time.set_timeScale(v);
    public static void Background() => shim::UnityEngine.Application.set_runInBackground(true);
}
