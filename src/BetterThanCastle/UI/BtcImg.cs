using System;
using UnityEngine;

namespace BetterThanCastle
{
    /// <summary>
    /// Pictures in the IMGUI menus (map previews, avatars, plates, pack thumbnails, replay previews, game sprites, colour pickers).
    /// The game renders in Linear colour space and IMGUI draws with sRGB writes off (so the menu's flat colours keep their gamma
    /// look): an sRGB texture is decoded to linear and written as is, every picture came out much darker than in the lobby (uGUI).
    /// For the picture alone the write is switched to sRGB, so its pixels are encoded back. Flat fills / icons stay as they were.
    /// </summary>
    internal static class BtcImg
    {
        private static bool _logged;

        private static bool Begin(out bool old)
        {
            old = false;
            if (Event.current == null || Event.current.type != EventType.Repaint) return false;
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return false;
            old = GL.sRGBWrite;
            if (!_logged) { _logged = true; BtcLog.Info("Img", "colour space Linear, IMGUI sRGB write " + (old ? "on" : "off") + (old ? "" : ": pictures drawn with sRGB write")); }
            if (old) return false;
            GL.sRGBWrite = true;
            return true;
        }

        internal static void Draw(Rect r, Texture t, ScaleMode mode = ScaleMode.StretchToFill, bool alpha = true)
        {
            if (t == null) return;
            bool old;
            bool on = Begin(out old);
            try { GUI.DrawTexture(r, t, mode, alpha); }
            finally { if (on) GL.sRGBWrite = old; }
        }

        internal static void DrawUv(Rect r, Texture t, Rect uv)
        {
            if (t == null) return;
            bool old;
            bool on = Begin(out old);
            try { GUI.DrawTextureWithTexCoords(r, t, uv); }
            finally { if (on) GL.sRGBWrite = old; }
        }
    }
}
