using System;
using System.Collections.Generic;
using Brix.Assets;
using Brix.UI.Builder.Menu;
using UnityEngine;

namespace BetterThanCastle
{
    /// <summary>
    /// The multiplayer maps and saved games the Maps tab shows, and the way a pick reaches the lobby: exactly the vanilla library
    /// calls (BaseMapLibraryMenu.SetSelectedMap / SetSelectedGamemode / SetSelectedPreset + SetSelectedAsLoaded, the lobby's
    /// new / load operation), so the host's choice goes to the clients through vanilla GameParam (no mod traffic, BC not needed).
    /// Thumbnails load asynchronously, a few per frame, only for cards on screen.
    /// </summary>
    internal static class BtcMapCatalog
    {
        internal sealed class Entry
        {
            internal Asset_Map A;
            internal string Key, Name, Lower;
            internal bool Save;
            internal bool ThumbAsked, HeightAsked, ThumbGot, HeightGot;
            internal Texture2D ThumbTex, HeightTex;
        }

        internal static readonly List<Entry> All = new List<Entry>();
        private static readonly Dictionary<string, Entry> ByKey = new Dictionary<string, Entry>();
        private static bool _loaded;
        private static int _thumbFrame = -1, _thumbsThisFrame;
        private const int ThumbsPerFrame = 3;

        internal static void Ensure() { if (!_loaded) Load(false); }

        internal static void Load(bool refresh)
        {
            _loaded = true;
            All.Clear(); ByKey.Clear();
            AssetQueryParameters q = AssetQueryParameters.AllSources | (refresh ? AssetQueryParameters.RefreshCache : 0);
            try { Add(AssetDispensary.maps.SendQuery(q, AssetPlayableContext.Multiplayer, false), false); }
            catch (Exception e) { BtcLog.Warn("Maps", "maps: " + e.Message); }
            try { Add(AssetDispensary.saves.SendQuery(q, AssetPlayableContext.Multiplayer, false), true); }
            catch (Exception e) { BtcLog.Warn("Maps", "saves: " + e.Message); }
            int saves = 0; for (int i = 0; i < All.Count; i++) if (All[i].Save) saves++;
            BtcLog.Info("Maps", "catalog: " + (All.Count - saves) + " maps, " + saves + " saves");
        }

        private static void Add(List<Asset_Map> list, bool save)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                Asset_Map a = list[i];
                // NOT filtered by Alive: closing the vanilla library calls FreeTextureAlloc on every map, which also sets Alive
                // false (our open patch opens and closes it at once): only the saves were left. Vanilla uses such maps too.
                if (a == null) continue;
                if (!save && !a.IsNewGame()) continue;
                string key = (save ? "s:" : "m:") + a.codename;
                if (ByKey.ContainsKey(key)) continue;
                string name = save && !string.IsNullOrEmpty(a.customName) ? a.customName : a.displayName;
                Entry e = new Entry { A = a, Key = key, Save = save, Name = name ?? a.codename };
                e.Lower = e.Name.ToLowerInvariant();
                All.Add(e);
                ByKey[key] = e;
            }
        }

        internal static Entry Get(string key) { Entry e; Ensure(); return key != null && ByKey.TryGetValue(key, out e) ? e : null; }

        internal static string KeyOf(Asset_Map a)
        {
            if (a == null) return null;
            return (a.IsNewGame() ? "m:" : "s:") + a.codename;
        }

        /// <summary>Preview of a card: the thumbnail or the heightmap (Maps tab switch). Loaded asynchronously, a few per frame; null
        /// until it arrived. Kept in our own fields: vanilla's queued async load hands the texture ONLY to the callback (the map's own
        /// thumbnail field stays empty), so waiting for Asset_Map.thumbnail showed no picture at all.</summary>
        internal static Texture2D Preview(Entry e, bool height)
        {
            if (e == null || e.A == null) return null;
            // a texture vanilla freed meanwhile (library closed) is a destroyed object: ask for it again
            if (e.ThumbGot && e.ThumbTex == null) { e.ThumbGot = false; e.ThumbAsked = false; }
            if (e.HeightGot && e.HeightTex == null) { e.HeightGot = false; e.HeightAsked = false; }
            if (height) { if (e.HeightTex != null) return e.HeightTex; if (e.A.heightmap != null) return e.HeightTex = e.A.heightmap; if (e.HeightAsked) return null; }
            else { if (e.ThumbTex != null) return e.ThumbTex; if (e.A.thumbnail != null) return e.ThumbTex = e.A.thumbnail; if (e.ThumbAsked) return null; }
            if (Time.frameCount != _thumbFrame) { _thumbFrame = Time.frameCount; _thumbsThisFrame = 0; }
            if (_thumbsThisFrame >= ThumbsPerFrame) return null;
            _thumbsThisFrame++;
            Entry en = e;
            try
            {
                if (height) { e.HeightAsked = true; e.A.Disk_ReadHeightmapAsync(delegate (Texture2D t) { en.HeightTex = t; en.HeightGot = t != null; }); }
                else { e.ThumbAsked = true; e.A.Disk_ReadThumbnailAsync(delegate (Texture2D t) { en.ThumbTex = t; en.ThumbGot = t != null; }); }
            }
            catch (Exception ex) { BtcLog.Warn("Maps", "preview " + e.Name + ": " + ex.Message); }
            return null;
        }

        internal static string Source(Entry e)
        {
            if (e.Save) return BtcReplayUI.T("Saved game", "Сохранение");
            switch (e.A.authorType)
            {
                case AssetAuthorType.Official: return BtcReplayUI.T("Official", "Официальная");
                case AssetAuthorType.Workshop: return BtcReplayUI.T("Workshop", "Воркшоп");
                default: return BtcReplayUI.T("Own map", "Своя карта");
            }
        }

        internal static string Size(Entry e)
        {
            switch (e.A.mapSize)
            {
                case Asset_Map.MapSize.Small: return BtcReplayUI.T("Small", "Маленькая");
                case Asset_Map.MapSize.Medium: return BtcReplayUI.T("Medium", "Средняя");
                case Asset_Map.MapSize.Large: return BtcReplayUI.T("Large", "Большая");
                default: return "";
            }
        }

        // ---------------------------------------------------------------- files
        /// <summary>Renames a saved game: only the "__CUSTOMNAME" value in its meta.json is replaced (vanilla Disk_WriteMeta cannot
        /// be used outside that game: it writes the loaded world's game mode and biome into the meta). The folder keeps its name.</summary>
        internal static bool Rename(Entry e, string name)
        {
            name = (name ?? "").Trim();
            if (e == null || !e.Save || name.Length == 0 || string.IsNullOrEmpty(e.A.path)) return false;
            try
            {
                string file = e.A.path.TrimEnd('/', '\\') + "/meta.json";
                string json = System.IO.File.ReadAllText(file, System.Text.Encoding.UTF8);
                System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex("(\"__CUSTOMNAME\"\\s*:\\s*)\"(?:[^\"\\\\]|\\\\.)*\"");
                if (!rx.IsMatch(json)) { BtcLog.Error("Maps", "rename: no __CUSTOMNAME in " + file); return false; }
                System.Text.StringBuilder q = new System.Text.StringBuilder("\"");
                foreach (char c in name)
                {
                    if (c == '"' || c == '\\') q.Append('\\').Append(c);
                    else if (c < ' ') q.Append(' ');
                    else q.Append(c);
                }
                q.Append('"');
                string value = q.ToString();
                json = rx.Replace(json, m => m.Groups[1].Value + value, 1);
                System.IO.File.WriteAllText(file, json, new System.Text.UTF8Encoding(false));
                e.A.customName = name;
                e.Name = name; e.Lower = name.ToLowerInvariant();
                BtcLog.Info("Maps", "renamed save " + e.Key);
                return true;
            }
            catch (Exception ex) { BtcLog.Error("Maps", "rename: " + ex.Message); return false; }
        }

        /// <summary>Opens Explorer on the folder that holds the map / save, with it selected.</summary>
        internal static void ShowInFolder(Entry e)
        {
            if (e == null || string.IsNullOrEmpty(e.A.path)) return;
            try
            {
                string p = e.A.path.Replace('/', '\\').TrimEnd('\\');
                if (System.IO.Directory.Exists(p) || System.IO.File.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\"");
                else
                {
                    string dir = System.IO.Path.GetDirectoryName(p);
                    if (System.IO.Directory.Exists(dir)) System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                }
            }
            catch (Exception ex) { BtcLog.Warn("Maps", "open folder: " + ex.Message); }
        }

        // ---------------------------------------------------------------- the pick
        /// <summary>Only the host of a lobby can pick (the vanilla library is host-only too).</summary>
        internal static bool CanApply
        {
            get
            {
                try { return LobbyMenu.IsHost && BtcGameplay.InLobby; }
                catch (Exception) { return false; }
            }
        }

        internal static bool IsCurrent(Entry e) { try { return e != null && GameParam.Map == e.A; } catch (Exception) { return false; } }

        internal static bool Apply(Entry e)
        {
            if (e == null || !CanApply) return false;
            try
            {
                LegacyLeftLobbyMenu.SelectedOperation = e.Save ? LegacyBaseMenu.Operation.MpLoadGameLibrary : LegacyBaseMenu.Operation.MpNewGameLibrary;
                BaseMapLibraryMenu.SetSelectedMap(e.A, AssetPlayableContext.Multiplayer, BaseAssetMenu.MenuGameContext.Normal, e.Save ? BaseAssetMenu.MenuTypeContext.Existing : BaseAssetMenu.MenuTypeContext.New);
                // vanilla takes the map's first game mode (often Grab the Gems): a new game starts on Conquest when the map has it
                if (!e.Save)
                {
                    List<Asset_Gamemode> modes = Modes(e);
                    Asset_Gamemode conquest = modes.Find(g => g != null && g.codename == BaseMapLibraryMenu.ConquestGamemodeCodeName);
                    if (conquest != null && GameParam.SelectedGamemode != conquest) BaseMapLibraryMenu.SetSelectedGamemode(e.A, conquest, AssetPlayableContext.Multiplayer);
                }
                BaseMapLibraryMenu.SetSelectedAsLoaded(false);
                BtcMapStore.Played(e.Key);
                BtcLog.Info("Maps", "picked " + e.Key);
                return true;
            }
            catch (Exception ex) { BtcLog.Error("Maps", "apply: " + ex); return false; }
        }

        internal static List<Asset_Gamemode> Modes(Entry e)
        {
            List<Asset_Gamemode> r = new List<Asset_Gamemode>();
            if (e == null) return r;
            try
            {
                if (e.Save) { Asset_Gamemode g = e.A.GetLastPlayedGamemode(); if (g != null) r.Add(g); }
                else r.AddRange(e.A.GetGamemodes(AssetPlayableContext.Multiplayer));
            }
            catch (Exception ex) { BtcLog.Warn("Maps", "modes: " + ex.Message); }
            return r;
        }

        internal static List<Asset_GamemodePreset> Presets(Asset_Gamemode g)
        {
            List<Asset_GamemodePreset> r = new List<Asset_GamemodePreset>();
            if (g == null) return r;
            try { r.AddRange(g.GetPresets(AssetQueryParameters.AllSources, AssetPlayableContext.Multiplayer)); }
            catch (Exception ex) { BtcLog.Warn("Maps", "presets: " + ex.Message); }
            return r;
        }

        internal static void SetMode(Entry e, Asset_Gamemode g)
        {
            if (e == null || g == null || !CanApply) return;
            try
            {
                BaseMapLibraryMenu.SetSelectedGamemode(e.A, g, AssetPlayableContext.Multiplayer);
                BaseMapLibraryMenu.SetSelectedAsLoaded(false);
            }
            catch (Exception ex) { BtcLog.Error("Maps", "mode: " + ex.Message); }
        }

        internal static void SetPreset(Asset_GamemodePreset p)
        {
            if (p == null || !CanApply) return;
            try
            {
                BaseMapLibraryMenu.SetSelectedPreset(p);
                BaseMapLibraryMenu.SetSelectedAsLoaded(false);
            }
            catch (Exception ex) { BtcLog.Error("Maps", "preset: " + ex.Message); }
        }
    }
}
