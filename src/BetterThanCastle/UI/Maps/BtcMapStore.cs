using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BetterThanCastle
{
    /// <summary>
    /// What the player built around the map list of the Maps tab (BtcMapsTab): own tabs with folders and their maps, favourites,
    /// notes, recently played maps. File configs/map-picker.txt (UTF-8, one record per line, fields split by TAB). A map is keyed
    /// "m:codename" (new game) or "s:codename" (saved game). The whole store is one text, so an undo step is a snapshot of it.
    /// </summary>
    internal static class BtcMapStore
    {
        internal sealed class Tab { internal string Id, Name; }
        internal sealed class Item { internal string Tab, Folder, Key; }

        internal static readonly List<Tab> Tabs = new List<Tab>();
        internal static readonly List<Item> Items = new List<Item>();
        internal static readonly List<KeyValuePair<string, string>> Folders = new List<KeyValuePair<string, string>>();   // tab id, folder path (also empty ones)
        internal static readonly HashSet<string> Favs = new HashSet<string>();
        internal static readonly Dictionary<string, string> Notes = new Dictionary<string, string>();
        internal static readonly List<string> Recent = new List<string>();
        private const int RecentMax = 20;
        private static bool _loaded;

        private static string FilePath { get { return BtcPaths.Config("map-picker.txt"); } }

        internal static void Ensure()
        {
            if (_loaded) return;
            _loaded = true;
            try { if (File.Exists(FilePath)) Parse(File.ReadAllText(FilePath, Encoding.UTF8)); }
            catch (Exception e) { BtcLog.Warn("Maps", "load: " + e.Message); }
        }

        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }

        internal static string Snapshot()
        {
            Ensure();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Tabs.Count; i++) sb.Append("tab\t").Append(Tabs[i].Id).Append('\t').Append(Clean(Tabs[i].Name)).Append('\n');
            for (int i = 0; i < Folders.Count; i++) sb.Append("folder\t").Append(Folders[i].Key).Append('\t').Append(Clean(Folders[i].Value)).Append('\n');
            for (int i = 0; i < Items.Count; i++) sb.Append("item\t").Append(Items[i].Tab).Append('\t').Append(Clean(Items[i].Folder)).Append('\t').Append(Items[i].Key).Append('\n');
            foreach (string f in Favs) sb.Append("fav\t").Append(f).Append('\n');
            foreach (KeyValuePair<string, string> n in Notes) sb.Append("note\t").Append(n.Key).Append('\t').Append(Clean(n.Value)).Append('\n');
            for (int i = 0; i < Recent.Count; i++) sb.Append("recent\t").Append(Recent[i]).Append('\n');
            return sb.ToString();
        }

        private static void Parse(string text)
        {
            Tabs.Clear(); Items.Clear(); Folders.Clear(); Favs.Clear(); Notes.Clear(); Recent.Clear();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                string[] p = line.Split('\t');
                if (p.Length < 2) continue;
                switch (p[0])
                {
                    case "tab": if (p.Length >= 3) Tabs.Add(new Tab { Id = p[1], Name = p[2] }); break;
                    case "folder": if (p.Length >= 3) Folders.Add(new KeyValuePair<string, string>(p[1], p[2])); break;
                    case "item": if (p.Length >= 4) Items.Add(new Item { Tab = p[1], Folder = p[2], Key = p[3] }); break;
                    case "fav": Favs.Add(p[1]); break;
                    case "note": if (p.Length >= 3 && p[2].Length > 0) Notes[p[1]] = p[2]; break;
                    case "recent": if (Recent.Count < RecentMax && !Recent.Contains(p[1])) Recent.Add(p[1]); break;
                }
            }
        }

        internal static void Restore(string snap)
        {
            Parse(snap ?? "");
            Save();
        }

        internal static void Save()
        {
            try { File.WriteAllText(FilePath, Snapshot(), new UTF8Encoding(false)); }
            catch (Exception e) { BtcLog.Warn("Maps", "save: " + e.Message); }
        }

        /// <summary>Runs a change with an undo step (the whole store before it) and saves.</summary>
        internal static void Change(string label, Action body)
        {
            Ensure();
            string before = Snapshot();
            body();
            Save();
            BtcUndo.Push(BtcMapsTab.Scope, label, delegate { Restore(before); }, null);
        }

        // ---------------------------------------------------------------- queries
        internal static Tab TabOf(string id) { for (int i = 0; i < Tabs.Count; i++) if (Tabs[i].Id == id) return Tabs[i]; return null; }

        internal static bool InTab(string tab, string key)
        {
            for (int i = 0; i < Items.Count; i++) if (Items[i].Tab == tab && Items[i].Key == key) return true;
            return false;
        }

        internal static Item ItemOf(string tab, string key)
        {
            for (int i = 0; i < Items.Count; i++) if (Items[i].Tab == tab && Items[i].Key == key) return Items[i];
            return null;
        }

        /// <summary>Folder paths of a tab in order: declared ones first, then the ones only items use; "" (root) is not listed.</summary>
        internal static List<string> FoldersOf(string tab)
        {
            List<string> r = new List<string>();
            for (int i = 0; i < Folders.Count; i++) if (Folders[i].Key == tab && Folders[i].Value.Length > 0 && !r.Contains(Folders[i].Value)) r.Add(Folders[i].Value);
            for (int i = 0; i < Items.Count; i++) if (Items[i].Tab == tab && Items[i].Folder.Length > 0 && !r.Contains(Items[i].Folder)) r.Add(Items[i].Folder);
            return r;
        }

        internal static int CountIn(string tab)
        {
            int n = 0;
            for (int i = 0; i < Items.Count; i++) if (Items[i].Tab == tab) n++;
            return n;
        }

        // ---------------------------------------------------------------- edits (callers wrap them in Change)
        internal static string NewTab(string name)
        {
            int n = 1;
            while (TabOf("t" + n) != null) n++;
            Tab t = new Tab { Id = "t" + n, Name = name };
            Tabs.Add(t);
            return t.Id;
        }

        internal static void DeleteTab(string id)
        {
            Tabs.RemoveAll(t => t.Id == id);
            Items.RemoveAll(i => i.Tab == id);
            Folders.RemoveAll(f => f.Key == id);
        }

        internal static void MoveTab(string id, int delta)
        {
            int i = Tabs.FindIndex(t => t.Id == id);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= Tabs.Count) return;
            Tab t0 = Tabs[i]; Tabs[i] = Tabs[j]; Tabs[j] = t0;
        }

        /// <summary>Puts a map into a tab folder (moves it there when it is already in the tab).</summary>
        internal static void Put(string tab, string folder, string key)
        {
            Item it = ItemOf(tab, key);
            if (it != null) { it.Folder = folder ?? ""; return; }
            Items.Add(new Item { Tab = tab, Folder = folder ?? "", Key = key });
        }

        internal static void Remove(string tab, string key) { Items.RemoveAll(i => i.Tab == tab && i.Key == key); }

        /// <summary>Moves a map of a tab right before another one (reorder by drag), also into that one's folder.</summary>
        internal static void MoveBefore(string tab, string key, string beforeKey)
        {
            Item it = ItemOf(tab, key), at = ItemOf(tab, beforeKey);
            if (it == null || at == null || it == at) return;
            Items.Remove(it);
            it.Folder = at.Folder;
            Items.Insert(Items.IndexOf(at), it);
        }

        internal static void AddFolder(string tab, string path)
        {
            for (int i = 0; i < Folders.Count; i++) if (Folders[i].Key == tab && Folders[i].Value == path) return;
            Folders.Add(new KeyValuePair<string, string>(tab, path));
        }

        /// <summary>Renames a folder and every sub folder under it ("A" -> "B" also moves "A/x" to "B/x").</summary>
        internal static void RenameFolder(string tab, string from, string to)
        {
            to = (to ?? "").Trim().Trim('/');
            if (to.Length == 0 || to == from) return;
            for (int i = 0; i < Folders.Count; i++)
                if (Folders[i].Key == tab && Under(Folders[i].Value, from)) Folders[i] = new KeyValuePair<string, string>(tab, to + Folders[i].Value.Substring(from.Length));
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].Tab == tab && Under(Items[i].Folder, from)) Items[i].Folder = to + Items[i].Folder.Substring(from.Length);
        }

        /// <summary>Deletes a folder: its maps go up to the parent folder.</summary>
        internal static void DeleteFolder(string tab, string path)
        {
            int cut = path.LastIndexOf('/');
            string parent = cut > 0 ? path.Substring(0, cut) : "";
            Folders.RemoveAll(f => f.Key == tab && Under(f.Value, path));
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].Tab == tab && Under(Items[i].Folder, path)) Items[i].Folder = parent;
        }

        private static bool Under(string f, string root) { return f == root || f.StartsWith(root + "/"); }

        internal static void ToggleFav(string key) { if (!Favs.Remove(key)) Favs.Add(key); }

        internal static void SetNote(string key, string text)
        {
            text = Clean(text).Trim();
            if (text.Length == 0) Notes.Remove(key); else Notes[key] = text;
        }

        internal static string NoteOf(string key) { string n; return key != null && Notes.TryGetValue(key, out n) ? n : ""; }

        /// <summary>A map was played: to the front of the recent list (no undo step).</summary>
        internal static void Played(string key)
        {
            Ensure();
            if (string.IsNullOrEmpty(key)) return;
            if (Recent.Count > 0 && Recent[0] == key) return;
            Recent.Remove(key);
            Recent.Insert(0, key);
            while (Recent.Count > RecentMax) Recent.RemoveAt(Recent.Count - 1);
            Save();
        }
    }
}
