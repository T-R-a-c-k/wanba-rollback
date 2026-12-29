// Mono binds internal calls by type name, so these reach engine functions whose C# wrappers were stripped from the game.
using System.Runtime.CompilerServices;
namespace UnityEngine
{
    public static class Rigidbody2D
    {
        [MethodImpl(MethodImplOptions.InternalCall)] public static extern bool get_simulated(object self);
        [MethodImpl(MethodImplOptions.InternalCall)] public static extern float get_gravityScale(object self);
        [MethodImpl(MethodImplOptions.InternalCall)] public static extern bool get_freezeRotation(object self);
        [MethodImpl(MethodImplOptions.InternalCall)] public static extern void set_sleepMode(object self, int mode);
    }
    public static class Collider2D { [MethodImpl(MethodImplOptions.InternalCall)] public static extern void get_offset_Injected(object self, out Vector2 v); }
    public static class CapsuleCollider2D { [MethodImpl(MethodImplOptions.InternalCall)] public static extern void get_size_Injected(object self, out Vector2 v); }
    public static class Physics2D { [MethodImpl(MethodImplOptions.InternalCall)] public static extern void SyncTransforms(); }
    public static class Time { [MethodImpl(MethodImplOptions.InternalCall)] public static extern void set_timeScale(float v); }
    public static class Application { [MethodImpl(MethodImplOptions.InternalCall)] public static extern void set_runInBackground(bool v); }
}
