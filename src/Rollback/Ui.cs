using System;
using UnityEngine;

// Minimal drawing helpers that only use the parts of Unity's old GUI that ship with the game.
static class Ui
{
    static GUIStyle style; static Texture2D white; public static float K = 1;
    static GUIStyle S(int size, Color c, TextAnchor a) { if (style == null) style = new GUIStyle(GUI.skin.label) { wordWrap = false }; style.fontSize = Math.Max(8, Mathf.RoundToInt(size * Screen.height / 720f)); style.alignment = a; style.normal.textColor = c; return style; }
    public static void Fill(Rect r, Color c) { if (!white) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); } var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white, ScaleMode.StretchToFill); GUI.color = o; }
    public static void Text(Rect r, string t, int size, Color c, bool center = false)
    {
        if (center) { var b = r; b.x += 1; b.y += 1; GUI.Label(b, t, S(size, new Color(0, 0, 0, c.a), TextAnchor.MiddleCenter)); }
        GUI.Label(r, t, S(size, c, center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft));
    }
    public static bool Button(Rect r, string t, bool enabled = true, bool on = false)
    {
        bool hover = enabled && r.Contains(Event.current.mousePosition); Fill(r, !enabled ? new Color(.2f, .2f, .22f) : on ? new Color(.75f, .45f, .12f) : hover ? new Color(.42f, .42f, .5f) : new Color(.3f, .3f, .36f));
        Text(r, t, 14, enabled ? Color.white : new Color(.55f, .55f, .55f), true);
        if (!hover || Event.current.type != EventType.MouseDown || Event.current.button != 0) return false; Event.current.Use(); return true;
    }
    public static float Width(string t) { S(14, Color.white, TextAnchor.MiddleLeft).CalcMinMaxWidth(new GUIContent(t), out _, out float w); return w; }
}
