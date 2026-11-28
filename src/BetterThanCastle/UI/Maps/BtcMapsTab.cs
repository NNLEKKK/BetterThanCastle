using System;
using System.Collections.Generic;
using Brix.Assets;
using UnityEngine;

namespace BetterThanCastle
{
    /// <summary>
    /// Maps tab (menu tab 17): the host's map choice in the lobby, instead of the vanilla map library (header master switch: off =
    /// the vanilla library opens again). Left: ready tabs (all, favourites, recent, official, workshop, own maps, saved games) and
    /// the player's own tabs with folders ("A/B" = sub folder). Middle: search, sort, cards; drag a card onto a tab or a folder to
    /// put it there, onto another card of an own tab to reorder. Right: the picked map, game mode and preset (host in the lobby),
    /// favourite, note, own tabs and folder. Click = pick, double click = pick and back to the lobby. Every change has an undo
    /// step (scope "maps"); tab, sort, search and the selection are remembered (BtcMenuState), the rest in map-picker.txt.
    /// </summary>
    internal sealed class BtcMapsTab : BtcMenuTab
    {
        internal static readonly BtcMapsTab Instance = new BtcMapsTab();
        internal const int TabId = 17;
        internal const string Scope = "maps";

        internal override int Id { get { return TabId; } }
        internal override bool IsActive { get { return BtcMenu.CurrentId == TabId; } }
        internal override string UndoScope { get { return Scope; } }
        internal override void ClearSearch() { Search = ""; }

        /// <summary>Master switch: our picker opens instead of the vanilla map library.</summary>
        internal static bool On { get { return BtcMenuState.Bool("maps:on", true); } set { BtcMenuState.SetBool("maps:on", value); } }

        private static string Tt(string en, string ru) { return BtcReplayUI.T(en, ru); }

        private static string CurTab { get { return BtcMenuState.Get("maps:tab", "all"); } set { BtcMenuState.Set("maps:tab", value); } }
        private static int Sort { get { return BtcMenuState.Int("maps:sort", 0); } set { BtcMenuState.SetInt("maps:sort", value); } }
        private static string Search { get { return BtcMenuState.Get("maps:search", ""); } set { BtcMenuState.Set("maps:search", value ?? ""); } }
        /// <summary>Cards show the heightmap instead of the thumbnail.</summary>
        private static bool Height { get { return BtcMenuState.Bool("maps:height", false); } set { BtcMenuState.SetBool("maps:height", value); } }
        private static string Sel { get { return BtcMenuState.Get("maps:sel", ""); } set { BtcMenuState.Set("maps:sel", value ?? ""); } }

        private static readonly string[] AutoIds = { "all", "fav", "recent", "official", "workshop", "own", "saves" };
        private static readonly int[] AutoIcons = { BtcReplayIcons.Grid, BtcReplayIcons.Star, BtcReplayIcons.Refresh, BtcReplayIcons.Check, BtcReplayIcons.Globe, BtcReplayIcons.Blueprint, BtcReplayIcons.Sessions };
        private static string AutoName(int i)
        {
            switch (i)
            {
                case 0: return Tt("All maps", "Все карты");
                case 1: return Tt("Favourites", "Избранное");
                case 2: return Tt("Recent", "Недавние");
                case 3: return Tt("Official", "Официальные");
                case 4: return Tt("Workshop", "Воркшоп");
                case 5: return Tt("Own maps", "Свои карты");
                default: return Tt("Saved games", "Сохранения");
            }
        }

        private static readonly string[] SortEn = { "Name", "Newest", "Size", "Rating" };
        private static readonly string[] SortRu = { "Имя", "Новые", "Размер", "Рейтинг" };

        // ---- drag and drop (targets in screen space, collected during the last repaint)
        private struct Target { internal Rect R; internal string Tab, Folder, Before; }
        private readonly List<Target> _targets = new List<Target>();
        private readonly List<Target> _next = new List<Target>();
        private string _press, _drag, _lastClick;
        private Vector2 _pressAt;
        private float _lastClickAt;
        private Vector2 _scroll, _railScroll, _sideScroll;
        private float _h = 100f, _railH = 100f, _sideH = 100f;
        private string _renameFolder, _renameText, _tabName;
        private string _tabNameFor;
        private string _saveName, _saveNameFor;

        private GUIStyle _ttl, _lbl, _dim, _small, _wrap, _field, _card;
        private int _fs = -1;

        private void Styles(int fs)
        {
            if (_fs == fs && _lbl != null) return;
            _fs = fs;
            GUIStyle b = BtcReplayUI.sBarLabel ?? BtcReplayUI.sLabel ?? GUI.skin.label;
            _ttl = new GUIStyle(b) { fontSize = Mathf.RoundToInt(fs * 1.15f), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            _ttl.normal.textColor = Color.white;
            _lbl = new GUIStyle(b) { fontSize = Mathf.RoundToInt(fs * 0.9f), alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false };
            _lbl.normal.textColor = Color.white;
            _dim = new GUIStyle(_lbl) { fontSize = Mathf.RoundToInt(fs * 0.75f) };
            _dim.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
            _small = new GUIStyle(_dim) { alignment = TextAnchor.MiddleRight };
            _wrap = new GUIStyle(_dim) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            _field = new GUIStyle(GUI.skin.textField) { fontSize = Mathf.RoundToInt(fs * 0.9f), alignment = TextAnchor.MiddleLeft };
            _card = new GUIStyle(_lbl) { fontSize = Mathf.RoundToInt(fs * 0.82f) };
        }

        private static Rect Scr(Rect r) { Vector2 p = GUIUtility.GUIToScreenPoint(new Vector2(r.x, r.y)); return new Rect(p.x, p.y, r.width, r.height); }

        private static void Fill(Rect r, Color c) { BtcReplayUI.Fill(r, c); }

        private static bool UserTab(string id) { return id != null && id.Length > 1 && id[0] == 't' && BtcMapStore.TabOf(id) != null; }

        // ---------------------------------------------------------------- list of the open tab
        private List<BtcMapCatalog.Entry> List(string tab)
        {
            List<BtcMapCatalog.Entry> r = new List<BtcMapCatalog.Entry>();
            if (UserTab(tab))
            {
                for (int i = 0; i < BtcMapStore.Items.Count; i++)
                {
                    BtcMapStore.Item it = BtcMapStore.Items[i];
                    if (it.Tab != tab) continue;
                    BtcMapCatalog.Entry e = BtcMapCatalog.Get(it.Key);
                    if (e != null) r.Add(e);
                }
            }
            else if (tab == "recent")
            {
                for (int i = 0; i < BtcMapStore.Recent.Count; i++) { BtcMapCatalog.Entry e = BtcMapCatalog.Get(BtcMapStore.Recent[i]); if (e != null) r.Add(e); }
            }
            else
            {
                for (int i = 0; i < BtcMapCatalog.All.Count; i++)
                {
                    BtcMapCatalog.Entry e = BtcMapCatalog.All[i];
                    bool keep;
                    switch (tab)
                    {
                        case "fav": keep = BtcMapStore.Favs.Contains(e.Key); break;
                        case "official": keep = !e.Save && e.A.authorType == AssetAuthorType.Official; break;
                        case "workshop": keep = !e.Save && e.A.authorType == AssetAuthorType.Workshop; break;
                        case "own": keep = !e.Save && e.A.authorType == AssetAuthorType.UGC; break;
                        case "saves": keep = e.Save; break;
                        default: keep = !e.Save; break;
                    }
                    if (keep) r.Add(e);
                }
                int s = Sort;
                r.Sort(delegate (BtcMapCatalog.Entry a, BtcMapCatalog.Entry b)
                {
                    int c = 0;
                    if (s == 1) c = b.A.ModifiedTime.CompareTo(a.A.ModifiedTime);
                    else if (s == 2) c = SizeRank(a).CompareTo(SizeRank(b));
                    else if (s == 3) c = b.A.Rating.CompareTo(a.A.Rating);
                    return c != 0 ? c : string.Compare(a.Lower, b.Lower, StringComparison.Ordinal);
                });
            }
            string q = Search.Trim().ToLowerInvariant();
            if (q.Length > 0) r.RemoveAll(e => e.Lower.IndexOf(q, StringComparison.Ordinal) < 0 && BtcMapStore.NoteOf(e.Key).ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0);
            return r;
        }

        private static int SizeRank(BtcMapCatalog.Entry e)
        {
            switch (e.A.mapSize) { case Asset_Map.MapSize.Large: return 0; case Asset_Map.MapSize.Medium: return 1; case Asset_Map.MapSize.Small: return 2; default: return 3; }
        }

        private int CountOf(string tab)
        {
            if (UserTab(tab)) return BtcMapStore.CountIn(tab);
            if (tab == "recent") return BtcMapStore.Recent.Count;
            int n = 0;
            for (int i = 0; i < BtcMapCatalog.All.Count; i++)
            {
                BtcMapCatalog.Entry e = BtcMapCatalog.All[i];
                switch (tab)
                {
                    case "fav": if (BtcMapStore.Favs.Contains(e.Key)) n++; break;
                    case "official": if (!e.Save && e.A.authorType == AssetAuthorType.Official) n++; break;
                    case "workshop": if (!e.Save && e.A.authorType == AssetAuthorType.Workshop) n++; break;
                    case "own": if (!e.Save && e.A.authorType == AssetAuthorType.UGC) n++; break;
                    case "saves": if (e.Save) n++; break;
                    default: if (!e.Save) n++; break;
                }
            }
            return n;
        }

        // ---------------------------------------------------------------- draw
        internal override void Draw(Rect area, int fs)
        {
            BtcMapStore.Ensure();
            BtcMapCatalog.Ensure();
            Styles(fs);
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == BtcMenu.MenuKeyMain)
            {
                GUIUtility.keyboardControl = 0;
                BtcMenu.PgDownFrame = Time.frameCount;
                ResourcePackManager.CloseMenu();
                e.Use();
                return;
            }
            BtcUi.ClickAway(e);
            if (e.type == EventType.Repaint) { _targets.Clear(); _targets.AddRange(_next); _next.Clear(); }
            HandleDrop(e);

            float pad = fs, ib = fs * 1.9f, y0 = area.y + fs * 0.4f;
            GUI.Label(new Rect(area.x + pad, y0, area.width * 0.3f, ib), Tt("Maps", "Карты"), _ttl);
            // header: status, refresh, master switch
            Rect sw = new Rect(area.xMax - pad - fs * 2.4f, y0 + (ib - fs * 1.2f) * 0.5f, fs * 2.4f, fs * 1.2f);
            bool on = On;
            if (BtcUi.HeaderSwitch(sw, on, on ? Tt("The mod's map choice opens in the lobby instead of the vanilla library (click: vanilla)", "В лобби открывается выбор карты мода вместо ванильного (клик: ванильный)")
                : Tt("Off: the vanilla map library opens in the lobby (click: the mod's map choice)", "Выкл.: в лобби открывается ванильный выбор карты (клик: выбор карты мода)")))
            {
                On = !on;
                bool was = on;
                BtcUndo.Push(Scope, Tt("Map choice of the mod", "Выбор карты мода"), delegate { On = was; }, null);
            }
            Rect rf = new Rect(sw.x - fs * 2.2f, y0 + (ib - fs * 1.4f) * 0.5f, fs * 1.4f, fs * 1.4f);
            BtcReplayIcons.Glyph(BtcReplayIcons.Refresh, rf, rf.Contains(e.mousePosition) ? Color.white : new Color(1f, 1f, 1f, 0.6f));
            BtcReplayIcons.Hint(rf, Tt("Read the map folders again (new maps, new saves)", "Перечитать папки карт (новые карты, новые сохранения)"));
            if (BtcSfx.Btn(rf, "", GUIStyle.none)) BtcMapCatalog.Load(true);
            string status = BtcMapCatalog.CanApply ? Tt("Host of the lobby: a click picks the map, a double click picks it and goes back", "Хост лобби: клик выбирает карту, двойной клик выбирает и возвращает в лобби")
                : Tt("Only the host of a lobby picks the map; here you can sort your maps", "Карту выбирает только хост в лобби; здесь можно разложить свои карты");
            GUI.Label(new Rect(area.x + pad + fs * 5f, y0, rf.x - area.x - pad - fs * 6f, ib), status, BtcMapCatalog.CanApply ? _lbl : _dim);

            float top = y0 + ib + fs * 0.4f;
            Rect body = new Rect(area.x, top, area.width, area.yMax - top);
            float railW = fs * 11f, sideW = Mathf.Min(fs * 17f, body.width * 0.32f);
            Rect rail = new Rect(body.x + pad * 0.5f, body.y, railW, body.height);
            Rect side = new Rect(body.xMax - sideW - pad * 0.5f, body.y, sideW, body.height);
            Rect mid = new Rect(rail.xMax + pad * 0.5f, body.y, side.x - rail.xMax - pad, body.height);
            Fill(new Rect(rail.xMax + pad * 0.25f, body.y, 1f, body.height), BtcMenu.Line);
            Fill(new Rect(side.x - pad * 0.25f, body.y, 1f, body.height), BtcMenu.Line);
            DrawRail(rail, fs);
            DrawMid(mid, fs);
            DrawSide(side, fs);
            DrawGhost(fs);
            BtcReplayIcons.DrawTip(fs, area.xMax, false);
        }

        // ---------------------------------------------------------------- left: tabs
        private void DrawRail(Rect r, int fs)
        {
            Event e = Event.current;
            float w = r.width - (_railH > r.height ? 12f : 0f);
            _railScroll = GUI.BeginScrollView(r, _railScroll, new Rect(0f, 0f, w, _railH));
            float y = 0f, h = fs * 2f;
            string cur = CurTab;
            for (int i = 0; i < AutoIds.Length; i++) y = RailRow(y, w, h, fs, AutoIds[i], AutoName(i), AutoIcons[i], cur, i == 1 ? "fav" : null);
            y += fs * 0.5f;
            GUI.Label(new Rect(fs * 0.4f, y, w - fs * 3f, fs * 1.4f), Tt("MY TABS", "МОИ ВКЛАДКИ"), _dim);
            Rect plus = new Rect(w - fs * 1.7f, y, fs * 1.4f, fs * 1.4f);
            BtcReplayIcons.Glyph(BtcReplayIcons.Plus, plus, plus.Contains(e.mousePosition) ? Color.white : BtcMenu.Accent);
            BtcReplayIcons.Hint(plus, Tt("New tab", "Новая вкладка"));
            if (BtcSfx.Btn(plus, "", GUIStyle.none))
            {
                string id = null;
                BtcMapStore.Change(Tt("New tab", "Новая вкладка"), delegate { id = BtcMapStore.NewTab(Tt("New tab", "Новая вкладка")); });
                if (id != null) { CurTab = id; _tabNameFor = null; }
            }
            y += fs * 1.6f;
            for (int i = 0; i < BtcMapStore.Tabs.Count; i++)
            {
                BtcMapStore.Tab t = BtcMapStore.Tabs[i];
                y = RailRow(y, w, h, fs, t.Id, t.Name, BtcReplayIcons.Folder, cur, t.Id);
            }
            if (BtcMapStore.Tabs.Count == 0)
            {
                float hh = _wrap.CalcHeight(new GUIContent(Tt("Make your own tabs with the +, then drag maps onto them.", "Создайте свои вкладки кнопкой +, потом перетащите на них карты.")), w - fs * 0.8f);
                GUI.Label(new Rect(fs * 0.4f, y, w - fs * 0.8f, hh), Tt("Make your own tabs with the +, then drag maps onto them.", "Создайте свои вкладки кнопкой +, потом перетащите на них карты."), _wrap);
                y += hh;
            }
            _railH = y + fs;
            GUI.EndScrollView();
        }

        private float RailRow(float y, float w, float h, int fs, string id, string name, int icon, string cur, string dropTab)
        {
            Rect row = new Rect(0f, y, w, h);
            bool sel = cur == id, hov = row.Contains(Event.current.mousePosition);
            bool dropHere = _drag != null && dropTab != null && hov;
            Fill(row, sel ? BtcMenu.AccentA(0.18f) : (dropHere ? BtcMenu.AccentA(0.3f) : new Color(1f, 1f, 1f, hov ? 0.06f : 0f)));
            if (sel) Fill(new Rect(row.x, row.y, 3f, row.height), BtcMenu.Accent);
            BtcReplayIcons.Glyph(icon, new Rect(row.x + fs * 0.5f, row.y + (h - fs * 1.1f) * 0.5f, fs * 1.1f, fs * 1.1f), sel ? BtcMenu.Accent : new Color(1f, 1f, 1f, 0.7f));
            GUI.Label(new Rect(row.x + fs * 2f, row.y, w - fs * 4.4f, h), name, _lbl);
            GUI.Label(new Rect(row.xMax - fs * 2.4f, row.y, fs * 2.1f, h), CountOf(id).ToString(), _small);
            if (dropTab != null && Event.current.type == EventType.Repaint) _next.Add(new Target { R = Scr(row), Tab = dropTab, Folder = "" });
            if (_drag == null && BtcSfx.Btn(row, "", GUIStyle.none) && cur != id) { CurTab = id; _scroll = Vector2.zero; BtcSfx.Tab(); }
            return y + h + 2f;
        }

        // ---------------------------------------------------------------- middle: toolbar + cards
        private void DrawMid(Rect r, int fs)
        {
            Event e = Event.current;
            string tab = CurTab;
            bool user = UserTab(tab);
            float x = r.x, y = r.y, bh = fs * 1.7f;
            // search
            Rect sf = new Rect(x, y, Mathf.Min(fs * 14f, r.width * 0.45f), bh);
            BtcReplayIcons.Glyph(BtcReplayIcons.Search, new Rect(sf.x + fs * 0.3f, sf.y + (bh - fs) * 0.5f, fs, fs), new Color(1f, 1f, 1f, 0.5f));
            Rect tf = new Rect(sf.x + fs * 1.6f, sf.y, sf.width - fs * 1.6f, bh);
            BtcUi.Field(tf);
            string s0 = Search;
            string s1 = GUI.TextField(tf, s0, 80, _field);
            if (s1 != s0) Search = s1;
            if (s1.Length == 0 && GUIUtility.keyboardControl == 0) GUI.Label(new Rect(tf.x + fs * 0.4f, tf.y, tf.width, bh), Tt("Search by name or note", "Поиск по имени или заметке"), _dim);
            x = sf.xMax + fs * 0.6f;
            if (!user && tab != "recent")
            {
                int so = Sort;
                Rect sb = new Rect(x, y, fs * 7f, bh);
                Fill(sb, new Color(1f, 1f, 1f, sb.Contains(e.mousePosition) ? 0.1f : 0.05f));
                BtcReplayIcons.Glyph(BtcReplayIcons.Sort, new Rect(sb.x + fs * 0.3f, sb.y + (bh - fs) * 0.5f, fs, fs), BtcMenu.Accent);
                GUI.Label(new Rect(sb.x + fs * 1.6f, sb.y, sb.width - fs * 1.6f, bh), BtcLang.Russian ? SortRu[so] : SortEn[so], _lbl);
                BtcReplayIcons.Hint(sb, Tt("Sort order (click: next)", "Сортировка (клик: следующая)"));
                if (BtcSfx.Btn(sb, "", GUIStyle.none)) { int was = so; Sort = (so + 1) % SortEn.Length; BtcUndo.Push(Scope, Tt("Sort order", "Сортировка"), delegate { Sort = was; }, null); }
                x = sb.xMax + fs * 0.6f;
            }
            {
                bool hm = Height;
                if (Icon(new Rect(x, y, bh, bh), hm ? BtcReplayIcons.Map : BtcReplayIcons.Image, hm ? Tt("Previews: heightmap (click: picture)", "Превью: карта высот (клик: картинка)") : Tt("Previews: picture (click: heightmap)", "Превью: картинка (клик: карта высот)")))
                {
                    Height = !hm;
                    BtcUndo.Push(Scope, Tt("Preview kind", "Вид превью"), delegate { Height = hm; }, null);
                }
                x += bh + fs * 0.6f;
            }
            if (user) x = UserTools(new Rect(x, y, r.xMax - x, bh), fs, tab);
            y += bh + fs * 0.5f;

            Rect view = new Rect(r.x, y, r.width, r.yMax - y);
            float w = view.width - (_h > view.height ? 14f : 0f);
            _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0f, 0f, w, _h));
            List<BtcMapCatalog.Entry> list = List(tab);
            float cw = fs * 9.5f, gap = fs * 0.5f;
            int cols = Mathf.Max(1, Mathf.FloorToInt((w + gap) / (cw + gap)));
            cw = (w - gap * (cols - 1)) / cols;
            float ch = cw * 0.62f + fs * 2.6f;
            float cy = 0f;
            if (list.Count == 0 && (!user || BtcMapStore.FoldersOf(tab).Count == 0))
            {
                string msg = user ? Tt("Empty tab: drag maps here from other tabs, or use the + of a map on the right.", "Пустая вкладка: перетащите сюда карты из других вкладок или нажмите + у карты справа.")
                    : (Search.Length > 0 ? Tt("Nothing found.", "Ничего не найдено.") : Tt("No maps here.", "Здесь нет карт."));
                GUI.Label(new Rect(0f, 0f, w, fs * 2f), msg, _dim);
                cy = fs * 2f;
            }
            if (user)
            {
                cy = Grid(cy, w, cols, cw, ch, gap, fs, list, tab, "");
                List<string> folders = BtcMapStore.FoldersOf(tab);
                for (int i = 0; i < folders.Count; i++)
                {
                    string f = folders[i];
                    cy = FolderHeader(cy, w, fs, tab, f, list);
                    if (BtcUi.IsOpen("maps:f:" + tab + ":" + f)) cy = Grid(cy, w, cols, cw, ch, gap, fs, list, tab, f);
                }
            }
            else cy = Grid(cy, w, cols, cw, ch, gap, fs, list, null, null);
            _h = cy + fs;
            GUI.EndScrollView();
        }

        private float UserTools(Rect r, int fs, string tab)
        {
            Event e = Event.current;
            BtcMapStore.Tab t = BtcMapStore.TabOf(tab);
            if (_tabNameFor != tab) { _tabNameFor = tab; _tabName = t.Name; }
            float x = r.x, bh = r.height;
            Rect nf = new Rect(x, r.y, Mathf.Min(fs * 9f, r.width * 0.4f), bh);
            BtcUi.Field(Scr(nf));
            string n1 = GUI.TextField(nf, _tabName ?? "", 40, _field);
            if (n1 != _tabName) _tabName = n1;
            // commit on Enter or a click elsewhere; an edit that lost focus another way (or an undo) shows the stored name again
            if (_tabName != t.Name)
            {
                bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
                if (enter || (e.type == EventType.MouseDown && !nf.Contains(e.mousePosition)))
                {
                    string nn = (_tabName ?? "").Trim();
                    if (nn.Length > 0) BtcMapStore.Change(Tt("Rename tab", "Переименовать вкладку"), delegate { t.Name = nn; });
                    else _tabName = t.Name;
                    if (enter) GUIUtility.keyboardControl = 0;
                }
                else if (GUIUtility.keyboardControl == 0 && e.type == EventType.Repaint) _tabName = t.Name;
            }
            BtcReplayIcons.Hint(nf, Tt("Name of this tab", "Название этой вкладки"));
            x = nf.xMax + fs * 0.5f;
            if (Icon(new Rect(x, r.y, bh, bh), BtcReplayIcons.Plus, Tt("New folder (a / in the name makes a sub folder)", "Новая папка (/ в названии делает подпапку)")))
            {
                string name = Tt("New folder", "Новая папка"), f = name;
                int k = 2;
                List<string> have = BtcMapStore.FoldersOf(tab);
                while (have.Contains(f)) f = name + " " + k++;
                string ff = f;
                BtcMapStore.Change(Tt("New folder", "Новая папка"), delegate { BtcMapStore.AddFolder(tab, ff); });
                _renameFolder = ff; _renameText = ff;
            }
            x += bh + fs * 0.3f;
            int idx = BtcMapStore.Tabs.IndexOf(t);
            if (idx > 0 && Icon(new Rect(x, r.y, bh, bh), BtcReplayIcons.ChevR, Tt("Move this tab up", "Поднять вкладку"), -90f)) BtcMapStore.Change(Tt("Move tab", "Переместить вкладку"), delegate { BtcMapStore.MoveTab(tab, -1); });
            x += bh + fs * 0.3f;
            if (idx < BtcMapStore.Tabs.Count - 1 && Icon(new Rect(x, r.y, bh, bh), BtcReplayIcons.ChevD, Tt("Move this tab down", "Опустить вкладку"))) BtcMapStore.Change(Tt("Move tab", "Переместить вкладку"), delegate { BtcMapStore.MoveTab(tab, 1); });
            x += bh + fs * 0.3f;
            if (Icon(new Rect(x, r.y, bh, bh), BtcReplayIcons.Trash, Tt("Delete this tab (Ctrl+Z brings it back; the maps stay in the game)", "Удалить эту вкладку (Ctrl+Z вернёт; сами карты не удаляются)")))
            {
                BtcSfx.Delete();
                BtcMapStore.Change(Tt("Delete tab", "Удалить вкладку"), delegate { BtcMapStore.DeleteTab(tab); });
                CurTab = "all";
                BtcMenu.Toast(Tt("Tab deleted (Ctrl+Z: undo)", "Вкладка удалена (Ctrl+Z: отменить)"), BtcReplayIcons.Trash);
            }
            return x + bh;
        }

        private bool Icon(Rect r, int icon, string tip, float rot = 0f)
        {
            bool hov = r.Contains(Event.current.mousePosition);
            Fill(r, new Color(1f, 1f, 1f, hov ? 0.12f : 0.05f));
            Rect g = new Rect(r.x + r.width * 0.2f, r.y + r.height * 0.2f, r.width * 0.6f, r.height * 0.6f);
            if (rot != 0f)
            {
                Matrix4x4 m = GUI.matrix;
                GUIUtility.RotateAroundPivot(rot, g.center);
                BtcReplayIcons.Glyph(icon, g, hov ? Color.white : new Color(1f, 1f, 1f, 0.75f));
                GUI.matrix = m;
            }
            else BtcReplayIcons.Glyph(icon, g, hov ? Color.white : new Color(1f, 1f, 1f, 0.75f));
            BtcReplayIcons.Hint(r, tip);
            return BtcSfx.Btn(r, "", GUIStyle.none);
        }

        private float FolderHeader(float y, float w, int fs, string tab, string f, List<BtcMapCatalog.Entry> shown)
        {
            Event e = Event.current;
            string key = "maps:f:" + tab + ":" + f;
            bool open = BtcUi.IsOpen(key);
            int depth = 0;
            for (int i = 0; i < f.Length; i++) if (f[i] == '/') depth++;
            float h = fs * 1.9f, ind = depth * fs * 1.2f;
            Rect row = new Rect(ind, y + fs * 0.3f, w - ind, h);
            bool hov = row.Contains(e.mousePosition);
            Fill(row, _drag != null && hov ? BtcMenu.AccentA(0.3f) : new Color(1f, 1f, 1f, hov ? 0.07f : 0.035f));
            if (e.type == EventType.Repaint) _next.Add(new Target { R = Scr(row), Tab = tab, Folder = f });
            BtcReplayIcons.Glyph(open ? BtcReplayIcons.ChevD : BtcReplayIcons.ChevR, new Rect(row.x + fs * 0.4f, row.y + (h - fs * 0.9f) * 0.5f, fs * 0.9f, fs * 0.9f), new Color(1f, 1f, 1f, 0.7f));
            BtcReplayIcons.Glyph(BtcReplayIcons.Folder, new Rect(row.x + fs * 1.6f, row.y + (h - fs * 1.1f) * 0.5f, fs * 1.1f, fs * 1.1f), BtcMenu.Accent);
            int n = 0;
            for (int i = 0; i < BtcMapStore.Items.Count; i++) if (BtcMapStore.Items[i].Tab == tab && BtcMapStore.Items[i].Folder == f) n++;
            float bx = row.xMax - h * 2.2f;
            Rect nameR = new Rect(row.x + fs * 3.1f, row.y, bx - row.x - fs * 3.4f, h);
            if (_renameFolder == f)
            {
                Rect tf = new Rect(nameR.x, row.y + h * 0.1f, nameR.width, h * 0.8f);
                BtcUi.Field(Scr(tf));
                GUI.SetNextControlName("mapsFolder");
                _renameText = GUI.TextField(tf, _renameText ?? "", 60, _field);
                if (GUI.GetNameOfFocusedControl() != "mapsFolder" && e.type == EventType.Repaint && GUIUtility.keyboardControl == 0) GUI.FocusControl("mapsFolder");
                bool done = (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) || (e.type == EventType.MouseDown && !tf.Contains(e.mousePosition));
                if (done)
                {
                    string to = (_renameText ?? "").Trim().Trim('/');
                    string from = f;
                    _renameFolder = null;
                    if (to.Length > 0 && to != from) BtcMapStore.Change(Tt("Rename folder", "Переименовать папку"), delegate { BtcMapStore.RenameFolder(tab, from, to); });
                    GUIUtility.keyboardControl = 0;
                }
            }
            else
            {
                int cut = f.LastIndexOf('/');
                GUI.Label(nameR, (cut >= 0 ? f.Substring(cut + 1) : f) + "   " + n, _lbl);
            }
            Rect ren = new Rect(bx, row.y + h * 0.15f, h * 0.7f, h * 0.7f), del = new Rect(bx + h * 1.0f, row.y + h * 0.15f, h * 0.7f, h * 0.7f);
            if (Icon(ren, BtcReplayIcons.Plate, Tt("Rename (a / makes a sub folder, e.g. 2v2/Small)", "Переименовать (/ делает подпапку, например 2v2/Маленькие)"))) { _renameFolder = f; _renameText = f; }
            if (Icon(del, BtcReplayIcons.Trash, Tt("Delete the folder (its maps move one level up; Ctrl+Z brings it back)", "Удалить папку (её карты поднимутся на уровень выше; Ctrl+Z вернёт)")))
            {
                BtcSfx.Delete();
                BtcMapStore.Change(Tt("Delete folder", "Удалить папку"), delegate { BtcMapStore.DeleteFolder(tab, f); });
            }
            if (_renameFolder != f && _drag == null && e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition) && !ren.Contains(e.mousePosition) && !del.Contains(e.mousePosition))
            {
                BtcUi.SetOpen(key, !open);
                BtcSfx.Switch(!open);
                e.Use();
            }
            return row.yMax + fs * 0.4f;
        }

        // cards of one folder of an own tab (folder != null) or the whole list (folder == null)
        private float Grid(float y, float w, int cols, float cw, float ch, float gap, int fs, List<BtcMapCatalog.Entry> list, string tab, string folder)
        {
            int col = 0;
            bool any = false;
            for (int i = 0; i < list.Count; i++)
            {
                BtcMapCatalog.Entry en = list[i];
                if (tab != null)
                {
                    BtcMapStore.Item it = BtcMapStore.ItemOf(tab, en.Key);
                    if (it == null || it.Folder != folder) continue;
                }
                any = true;
                Rect r = new Rect(col * (cw + gap), y, cw, ch);
                if (r.yMax >= _scroll.y - ch && r.y <= _scroll.y + Screen.height) Card(r, fs, en, tab);
                col++;
                if (col >= cols) { col = 0; y += ch + gap; }
            }
            if (col > 0) y += ch + gap;
            if (!any && tab != null && folder.Length > 0) y += 0f;
            return y;
        }

        private void Card(Rect r, int fs, BtcMapCatalog.Entry en, string tab)
        {
            Event e = Event.current;
            bool sel = Sel == en.Key, cur = BtcMapCatalog.IsCurrent(en), hov = r.Contains(e.mousePosition);
            Fill(r, new Color(1f, 1f, 1f, hov ? 0.09f : 0.045f));
            Rect img = new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.width * 0.62f - 6f);
            Texture2D t = BtcMapCatalog.Preview(en, Height);
            if (t != null) BtcImg.Draw(img, t, Height ? ScaleMode.ScaleToFit : ScaleMode.ScaleAndCrop);
            else { Fill(img, new Color(0f, 0f, 0f, 0.35f)); BtcReplayIcons.Glyph(en.Save ? BtcReplayIcons.Sessions : BtcReplayIcons.Map, new Rect(img.center.x - fs, img.center.y - fs, fs * 2f, fs * 2f), new Color(1f, 1f, 1f, 0.25f)); }
            if (cur) { Frame(r, BtcMenu.Accent, 2f); }
            else if (sel) Frame(r, new Color(1f, 1f, 1f, 0.8f), 1f);
            GUI.Label(new Rect(r.x + fs * 0.4f, img.yMax + fs * 0.15f, r.width - fs * 0.8f, fs * 1.2f), en.Name, _card);
            string sub = BtcMapCatalog.Size(en);
            string src = BtcMapCatalog.Source(en);
            GUI.Label(new Rect(r.x + fs * 0.4f, img.yMax + fs * 1.25f, r.width - fs * 0.8f, fs * 1.1f), sub.Length > 0 ? sub + "  ·  " + src : src, _dim);
            // star (own click handling: the card below takes the rest)
            Rect star = new Rect(img.xMax - fs * 1.5f, img.y + fs * 0.25f, fs * 1.25f, fs * 1.25f);
            bool fav = BtcMapStore.Favs.Contains(en.Key);
            if (fav || hov) BtcReplayIcons.Glyph(BtcReplayIcons.Star, star, fav ? new Color(1f, 0.82f, 0.25f, 1f) : new Color(1f, 1f, 1f, star.Contains(e.mousePosition) ? 0.9f : 0.45f));
            if (BtcMapStore.NoteOf(en.Key).Length > 0)
            {
                Rect nr = new Rect(img.x + fs * 0.25f, img.y + fs * 0.25f, fs * 1.2f, fs * 1.2f);
                BtcReplayIcons.Glyph(BtcReplayIcons.Chat, nr, new Color(1f, 1f, 1f, 0.85f));
                BtcReplayIcons.Hint(nr, BtcMapStore.NoteOf(en.Key));
            }
            if (cur) BtcReplayIcons.Hint(new Rect(r.x, r.y, r.width, fs * 0.01f + img.height), Tt("Picked for this lobby", "Выбрана для этого лобби"));
            if (tab != null && e.type == EventType.Repaint) _next.Add(new Target { R = Scr(r), Tab = tab, Before = en.Key });
            if (e.type == EventType.MouseDown && e.button == 0 && hov)
            {
                if (star.Contains(e.mousePosition))
                {
                    string k = en.Key;
                    BtcMapStore.Change(fav ? Tt("Remove from favourites", "Убрать из избранного") : Tt("Add to favourites", "В избранное"), delegate { BtcMapStore.ToggleFav(k); });
                    BtcSfx.Switch(!fav);
                }
                else { _press = en.Key; _pressAt = GUIUtility.GUIToScreenPoint(e.mousePosition); }
                e.Use();
            }
        }

        private static void Frame(Rect r, Color c, float t)
        {
            Fill(new Rect(r.x, r.y, r.width, t), c); Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y, t, r.height), c); Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        // ---------------------------------------------------------------- press / drag / drop / click (top level, screen space)
        private void HandleDrop(Event e)
        {
            if (_press == null) return;
            if (e.type == EventType.Repaint && !Input.GetMouseButton(0)) { _press = null; _drag = null; return; }   // released outside the window
            Vector2 m = GUIUtility.GUIToScreenPoint(e.mousePosition);
            if (e.type == EventType.MouseDrag && _drag == null && (m - _pressAt).sqrMagnitude > 64f) { _drag = _press; e.Use(); return; }
            if (e.type != EventType.MouseUp && e.rawType != EventType.MouseUp) return;
            string key = _press, drag = _drag;
            _press = null; _drag = null;
            if (drag == null) { Click(key); e.Use(); return; }
            for (int i = _targets.Count - 1; i >= 0; i--)
            {
                Target t = _targets[i];
                if (!t.R.Contains(m)) continue;
                if (t.Before != null)
                {
                    if (t.Before == drag) break;
                    string tab = t.Tab, before = t.Before;
                    if (BtcMapStore.InTab(tab, drag)) BtcMapStore.Change(Tt("Reorder maps", "Порядок карт"), delegate { BtcMapStore.MoveBefore(tab, drag, before); });
                    else
                    {
                        BtcMapStore.Item at = BtcMapStore.ItemOf(tab, before);
                        string f = at != null ? at.Folder : "";
                        BtcMapStore.Change(Tt("Add map to the tab", "Карта во вкладку"), delegate { BtcMapStore.Put(tab, f, drag); BtcMapStore.MoveBefore(tab, drag, before); });
                    }
                }
                else
                {
                    string tab = t.Tab, folder = t.Folder ?? "";
                    if (tab == "fav") { if (!BtcMapStore.Favs.Contains(drag)) BtcMapStore.Change(Tt("Add to favourites", "В избранное"), delegate { BtcMapStore.Favs.Add(drag); }); }
                    else
                    {
                        BtcMapStore.Change(Tt("Put map into the tab", "Карта во вкладку"), delegate { BtcMapStore.Put(tab, folder, drag); });
                        BtcMapStore.Tab tt = BtcMapStore.TabOf(tab);
                        BtcMenu.Toast((tt != null ? tt.Name : "") + (folder.Length > 0 ? " / " + folder : "") + ": " + Name(drag), BtcReplayIcons.Folder);
                    }
                }
                BtcSfx.Ok();
                break;
            }
            e.Use();
        }

        private static string Name(string key) { BtcMapCatalog.Entry en = BtcMapCatalog.Get(key); return en != null ? en.Name : key; }

        private void Click(string key)
        {
            bool dbl = _lastClick == key && Time.realtimeSinceStartup - _lastClickAt < 0.35f;
            _lastClick = key; _lastClickAt = Time.realtimeSinceStartup;
            Sel = key;
            BtcMapCatalog.Entry en = BtcMapCatalog.Get(key);
            if (en == null || !BtcMapCatalog.CanApply) return;
            if (!BtcMapCatalog.IsCurrent(en)) Pick(en);
            if (dbl) ResourcePackManager.CloseMenu();
        }

        private void Pick(BtcMapCatalog.Entry en)
        {
            BtcMapCatalog.Entry old = null;
            try { old = BtcMapCatalog.Get(BtcMapCatalog.KeyOf(GameParam.Map)); } catch (Exception) { }
            if (!BtcMapCatalog.Apply(en)) return;
            BtcSfx.Ok();
            if (old != null && old != en) BtcUndo.Push(Scope, Tt("Pick map", "Выбор карты"), delegate { BtcMapCatalog.Apply(old); }, null);
        }

        private void DrawGhost(int fs)
        {
            if (_drag == null) return;
            Event e = Event.current;
            Vector2 m = e.mousePosition;
            string n = Name(_drag);
            Rect r = new Rect(m.x + fs * 0.8f, m.y + fs * 0.4f, Mathf.Min(fs * 14f, _lbl.CalcSize(new GUIContent(n)).x + fs * 2.6f), fs * 1.7f);
            Fill(r, new Color(0.08f, 0.1f, 0.12f, 0.95f));
            Frame(r, BtcMenu.Accent, 1f);
            BtcReplayIcons.Glyph(BtcReplayIcons.Map, new Rect(r.x + fs * 0.35f, r.y + fs * 0.3f, fs * 1.1f, fs * 1.1f), BtcMenu.Accent);
            GUI.Label(new Rect(r.x + fs * 1.7f, r.y, r.width - fs * 1.9f, r.height), n, _lbl);
        }

        // ---------------------------------------------------------------- right: the selected map
        private void DrawSide(Rect r, int fs)
        {
            Event e = Event.current;
            BtcMapCatalog.Entry en = BtcMapCatalog.Get(Sel);
            if (en == null) { try { en = BtcMapCatalog.Get(BtcMapCatalog.KeyOf(GameParam.Map)); } catch (Exception) { } }
            if (en == null)
            {
                GUI.Label(new Rect(r.x, r.y, r.width, fs * 3f), Tt("Click a map to see it here.", "Кликните по карте, чтобы увидеть её здесь."), _wrap);
                return;
            }
            float w = r.width - (_sideH > r.height ? 12f : 0f);
            _sideScroll = GUI.BeginScrollView(r, _sideScroll, new Rect(0f, 0f, w, _sideH));
            float y = 0f;
            Rect img = new Rect(0f, 0f, w, w * 0.62f);
            Texture2D t = BtcMapCatalog.Preview(en, Height);
            if (t != null) BtcImg.Draw(img, t, Height ? ScaleMode.ScaleToFit : ScaleMode.ScaleAndCrop); else Fill(img, new Color(0f, 0f, 0f, 0.35f));
            y = img.yMax + fs * 0.4f;
            // title (a saved game is renamed right here) + "show in folder"
            float ob = fs * 1.6f;
            Rect titleR = new Rect(0f, y, w - ob - fs * 0.4f, fs * 1.6f);
            if (en.Save)
            {
                if (_saveNameFor != en.Key) { _saveNameFor = en.Key; _saveName = en.Name; }
                BtcUi.Field(Scr(titleR));
                _saveName = GUI.TextField(titleR, _saveName ?? "", 60, _field);
                if (_saveName != en.Name)
                {
                    bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
                    if (enter || (e.type == EventType.MouseDown && !titleR.Contains(e.mousePosition)))
                    {
                        string was = en.Name, to = (_saveName ?? "").Trim();
                        BtcMapCatalog.Entry se = en;
                        if (to.Length > 0 && BtcMapCatalog.Rename(se, to))
                        {
                            BtcSfx.Ok();
                            BtcUndo.Push(Scope, Tt("Rename saved game", "Переименовать сохранение"), delegate { BtcMapCatalog.Rename(se, was); _saveNameFor = null; }, null);
                        }
                        else BtcSfx.Warn();
                        _saveName = se.Name;
                        if (enter) GUIUtility.keyboardControl = 0;
                    }
                    else if (GUIUtility.keyboardControl == 0 && e.type == EventType.Repaint) _saveName = en.Name;
                }
                BtcReplayIcons.Hint(titleR, Tt("Name of the saved game (Enter: rename)", "Название сохранения (Enter: переименовать)"));
            }
            else GUI.Label(titleR, en.Name, _ttl);
            if (Icon(new Rect(w - ob, y, ob, ob), BtcReplayIcons.Folder, Tt("Show in its folder (Explorer opens with it selected)", "Показать в папке (откроется проводник, она будет выделена)")))
                BtcMapCatalog.ShowInFolder(en);
            y += fs * 1.8f;
            string size = BtcMapCatalog.Size(en);
            GUI.Label(new Rect(0f, y, w, fs * 1.2f), BtcMapCatalog.Source(en) + (size.Length > 0 ? "  ·  " + size : ""), _dim);
            y += fs * 1.4f;
            string desc = en.A.description;
            if (!string.IsNullOrEmpty(desc))
            {
                if (desc.Length > 300) desc = desc.Substring(0, 300) + "...";
                float dh = Mathf.Min(_wrap.CalcHeight(new GUIContent(desc), w), fs * 6f);
                GUI.Label(new Rect(0f, y, w, dh), desc, _wrap);
                y += dh + fs * 0.4f;
            }

            bool cur = BtcMapCatalog.IsCurrent(en);
            if (BtcMapCatalog.CanApply)
            {
                Rect pb = new Rect(0f, y, w, fs * 2.1f);
                bool hp = pb.Contains(e.mousePosition);
                Fill(pb, cur ? BtcMenu.AccentA(0.22f) : BtcMenu.AccentA(hp ? 0.75f : 0.55f));
                GUI.Label(new Rect(pb.x + fs * 0.6f, pb.y, pb.width - fs, pb.height), cur ? Tt("Picked for this lobby", "Выбрана для этого лобби") : Tt("Pick this map", "Выбрать эту карту"), _lbl);
                if (!cur && BtcSfx.Btn(pb, "", GUIStyle.none)) Pick(en);
                y += pb.height + fs * 0.5f;
                if (cur)
                {
                    y = Modes(y, w, fs, en);
                    y = Spawns(y, w, fs);
                    Rect back = new Rect(0f, y, w, fs * 1.8f);
                    Fill(back, new Color(1f, 1f, 1f, back.Contains(e.mousePosition) ? 0.12f : 0.06f));
                    GUI.Label(new Rect(back.x + fs * 0.6f, back.y, back.width, back.height), Tt("Back to the lobby", "Вернуться в лобби"), _lbl);
                    if (BtcSfx.Btn(back, "", GUIStyle.none)) ResourcePackManager.CloseMenu();
                    y += back.height + fs * 0.6f;
                }
            }

            // favourite
            bool fav = BtcMapStore.Favs.Contains(en.Key);
            Rect fr = new Rect(0f, y, w, fs * 1.7f);
            Fill(fr, new Color(1f, 1f, 1f, fr.Contains(e.mousePosition) ? 0.08f : 0.035f));
            BtcReplayIcons.Glyph(BtcReplayIcons.Star, new Rect(fr.x + fs * 0.4f, fr.y + fs * 0.3f, fs * 1.1f, fs * 1.1f), fav ? new Color(1f, 0.82f, 0.25f, 1f) : new Color(1f, 1f, 1f, 0.5f));
            GUI.Label(new Rect(fr.x + fs * 1.9f, fr.y, fr.width, fr.height), fav ? Tt("In favourites", "В избранном") : Tt("Add to favourites", "Добавить в избранное"), _lbl);
            if (BtcSfx.Btn(fr, "", GUIStyle.none)) { string k = en.Key; BtcMapStore.Change(fav ? Tt("Remove from favourites", "Убрать из избранного") : Tt("Add to favourites", "В избранное"), delegate { BtcMapStore.ToggleFav(k); }); }
            y += fr.height + fs * 0.5f;

            // note
            GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("NOTE", "ЗАМЕТКА"), _dim);
            y += fs * 1.2f;
            Rect nf = new Rect(0f, y, w, fs * 1.7f);
            BtcUi.Field(Scr(nf));
            string n0 = BtcMapStore.NoteOf(en.Key);
            string n1 = GUI.TextField(nf, n0, 120, _field);
            if (n1 != n0)
            {
                string k = en.Key, was = n0;
                BtcMapStore.SetNote(k, n1);
                BtcMapStore.Save();
                BtcUndo.Push(Scope, Tt("Map note", "Заметка к карте"), delegate { BtcMapStore.SetNote(k, was); BtcMapStore.Save(); }, "note:" + k);
            }
            if (n1.Length == 0 && GUIUtility.keyboardControl == 0) GUI.Label(new Rect(nf.x + fs * 0.4f, nf.y, nf.width, nf.height), Tt("e.g. for 2v2, test, too big", "например: для 2v2, тест, слишком большая"), _dim);
            y += nf.height + fs * 0.6f;

            // own tabs: membership, folder in the open tab
            GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("MY TABS", "МОИ ВКЛАДКИ"), _dim);
            y += fs * 1.3f;
            if (BtcMapStore.Tabs.Count == 0) { GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("No own tabs yet (+ on the left).", "Своих вкладок пока нет (+ слева)."), _dim); y += fs * 1.4f; }
            for (int i = 0; i < BtcMapStore.Tabs.Count; i++)
            {
                BtcMapStore.Tab tb = BtcMapStore.Tabs[i];
                bool inn = BtcMapStore.InTab(tb.Id, en.Key);
                Rect tr = new Rect(0f, y, w, fs * 1.6f);
                Fill(tr, inn ? BtcMenu.AccentA(0.16f) : new Color(1f, 1f, 1f, tr.Contains(e.mousePosition) ? 0.07f : 0.03f));
                BtcReplayIcons.Glyph(inn ? BtcReplayIcons.Check : BtcReplayIcons.Plus, new Rect(tr.x + fs * 0.4f, tr.y + fs * 0.3f, fs, fs), inn ? BtcMenu.Accent : new Color(1f, 1f, 1f, 0.55f));
                GUI.Label(new Rect(tr.x + fs * 1.8f, tr.y, tr.width - fs * 2f, tr.height), tb.Name, _lbl);
                BtcReplayIcons.Hint(tr, inn ? Tt("In this tab (click: take it out)", "В этой вкладке (клик: убрать)") : Tt("Click: put into this tab", "Клик: положить в эту вкладку"));
                if (BtcSfx.Btn(tr, "", GUIStyle.none))
                {
                    string id = tb.Id, k = en.Key;
                    BtcMapStore.Change(inn ? Tt("Take map out of the tab", "Убрать карту из вкладки") : Tt("Put map into the tab", "Карта во вкладку"), delegate { if (inn) BtcMapStore.Remove(id, k); else BtcMapStore.Put(id, "", k); });
                }
                y += tr.height + 2f;
            }
            string ct = CurTab;
            if (UserTab(ct) && BtcMapStore.InTab(ct, en.Key))
            {
                y += fs * 0.4f;
                GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("FOLDER IN THIS TAB", "ПАПКА В ЭТОЙ ВКЛАДКЕ"), _dim);
                y += fs * 1.3f;
                BtcMapStore.Item it = BtcMapStore.ItemOf(ct, en.Key);
                List<string> fl = BtcMapStore.FoldersOf(ct);
                fl.Insert(0, "");
                float cx = 0f;
                for (int i = 0; i < fl.Count; i++)
                {
                    string f = fl[i], label = f.Length == 0 ? Tt("(no folder)", "(без папки)") : f;
                    float cwid = Mathf.Min(w, _dim.CalcSize(new GUIContent(label)).x + fs * 1.2f);
                    if (cx > 0f && cx + cwid > w) { cx = 0f; y += fs * 1.6f; }
                    Rect cr = new Rect(cx, y, cwid, fs * 1.4f);
                    bool on = it != null && it.Folder == f;
                    Fill(cr, on ? BtcMenu.AccentA(0.35f) : new Color(1f, 1f, 1f, cr.Contains(e.mousePosition) ? 0.1f : 0.05f));
                    GUI.Label(new Rect(cr.x + fs * 0.6f, cr.y, cr.width, cr.height), label, on ? _lbl : _dim);
                    if (!on && BtcSfx.Btn(cr, "", GUIStyle.none)) { string k = en.Key, tabId = ct, ff = f; BtcMapStore.Change(Tt("Move map to a folder", "Карта в папку"), delegate { BtcMapStore.Put(tabId, ff, k); }); }
                    cx += cwid + fs * 0.3f;
                }
                y += fs * 1.8f;
            }
            _sideH = y + fs;
            GUI.EndScrollView();
        }

        // game mode + preset of the picked map (host in the lobby)
        private float Modes(float y, float w, int fs, BtcMapCatalog.Entry en)
        {
            Asset_Gamemode curMode = null; Asset_GamemodePreset curPreset = null;
            try { curMode = GameParam.Gamemode; curPreset = GameParam.Preset; } catch (Exception) { }
            List<Asset_Gamemode> modes = BtcMapCatalog.Modes(en);
            if (modes.Count > 0)
            {
                GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("GAME MODE", "РЕЖИМ"), _dim);
                y += fs * 1.3f;
                y = Chips(y, w, fs, modes.Count, i => modes[i].displayName, i => modes[i] == curMode, i =>
                {
                    Asset_Gamemode was = curMode, to = modes[i];
                    BtcMapCatalog.SetMode(en, to);
                    if (was != null) BtcUndo.Push(Scope, Tt("Game mode", "Режим"), delegate { BtcMapCatalog.SetMode(en, was); }, null);
                }, en.Save);
            }
            List<Asset_GamemodePreset> presets = BtcMapCatalog.Presets(curMode);
            if (presets.Count > 0)
            {
                GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("PRESET", "ПРЕСЕТ"), _dim);
                y += fs * 1.3f;
                y = Chips(y, w, fs, presets.Count, i => presets[i].displayName, i => presets[i] == curPreset, i =>
                {
                    Asset_GamemodePreset was = curPreset, to = presets[i];
                    BtcMapCatalog.SetPreset(to);
                    if (was != null) BtcUndo.Push(Scope, Tt("Preset", "Пресет"), delegate { BtcMapCatalog.SetPreset(was); }, null);
                }, false);
            }
            return y + fs * 0.2f;
        }

        // ---------------------------------------------------------------- start positions (BtcSpawnPick: host table, msg 65, applied by the gamemode Lua at start)
        private sealed class Slot { internal int Faction; internal string Names; }
        private readonly List<Slot> _slots = new List<Slot>();
        private float _slotsAt;
        private int _spawnSel = -1;

        private void RefreshSlots()
        {
            if (Time.unscaledTime < _slotsAt) return;
            _slotsAt = Time.unscaledTime + 0.5f;
            _slots.Clear();
            Brix.Network.UNetManager m = Brix.Network.UNetManager.instance;
            if (m == null || m.LobbyPlayerList == null) return;
            for (int i = 0; i < m.LobbyPlayerList.Count; i++)
            {
                Brix.Network.LobbyPlayer p = m.LobbyPlayerList[i];
                if (p == null || BtcLobby.IsSpecNum(p.factionNumber)) continue;
                Slot s = _slots.Find(x => x.Faction == p.factionNumber);
                if (s == null) { s = new Slot { Faction = p.factionNumber, Names = "" }; _slots.Add(s); }
                string n = BtcNick.Plain(p.playerName ?? "?");
                if (n.Length > 18) n = n.Substring(0, 18);
                s.Names = s.Names.Length == 0 ? n : s.Names + ", " + n;
            }
            _slots.Sort((a, b) => a.Faction.CompareTo(b.Faction));
        }

        private static Sprite FlagOf(int faction)
        {
            try
            {
                GameParam.FactionInfo[] fi = GameParam.CurrentFactionInfos;
                return fi != null && faction >= 0 && faction < fi.Length && fi[faction] != null ? fi[faction].Icon : null;
            }
            catch (Exception) { return null; }
        }

        private static void DrawSprite(Rect r, Sprite s)
        {
            if (s == null || s.texture == null) return;
            Rect tr = s.textureRect;
            BtcImg.DrawUv(r, s.texture, new Rect(tr.x / s.texture.width, tr.y / s.texture.height, tr.width / s.texture.width, tr.height / s.texture.height));
        }

        private float Spawns(float y, float w, int fs)
        {
            Event e = Event.current;
            GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("START POSITIONS", "СТАРТОВЫЕ ПОЗИЦИИ"), _dim);
            y += fs * 1.3f;
            if (!BtcNetworkGate.Enabled)
            {
                GUI.Label(new Rect(0f, y, w, fs * 2.4f), Tt("Needs BetterConnection (every player with the mod).", "Нужен BetterConnection (у всех игроков мод)."), _wrap);
                return y + fs * 2.6f;
            }
            RefreshSlots();
            if (_slots.Count == 0) { GUI.Label(new Rect(0f, y, w, fs * 1.2f), Tt("No players in the lobby yet.", "В лобби пока нет игроков."), _dim); return y + fs * 1.6f; }
            // slots: click one, then a yellow start point on the map
            for (int i = 0; i < _slots.Count; i++)
            {
                Slot s = _slots[i];
                Vector2 a, q;
                bool has = BtcSpawnPick.Assign.TryGetValue(s.Faction, out a), req = BtcSpawnPick.Requests.TryGetValue(s.Faction, out q);
                bool sel = _spawnSel == s.Faction;
                float h = fs * 1.7f;
                Rect row = new Rect(0f, y, w, h);
                Fill(row, sel ? BtcMenu.AccentA(0.3f) : new Color(1f, 1f, 1f, row.Contains(e.mousePosition) ? 0.08f : 0.035f));
                DrawSprite(new Rect(row.x + fs * 0.3f, row.y + fs * 0.2f, fs * 1.3f, fs * 1.3f), FlagOf(s.Faction));
                string st = has ? Tt("picked", "выбрано") : Tt("as in vanilla", "как в ванили");
                if (sel) st = Tt("click a yellow point", "кликните жёлтую точку");
                float bx = row.xMax;
                if (req)
                {
                    bx -= h;
                    if (Icon(new Rect(bx, row.y + h * 0.1f, h * 0.8f, h * 0.8f), BtcReplayIcons.Cross, Tt("Refuse the request", "Отклонить запрос"))) BtcSpawnPick.HostReject(s.Faction);
                    bx -= h;
                    if (Icon(new Rect(bx, row.y + h * 0.1f, h * 0.8f, h * 0.8f), BtcReplayIcons.Check, Tt("Give the requested point", "Дать запрошенную точку"))) { Vector2? was = has ? (Vector2?)a : null; int f = s.Faction; BtcSpawnPick.HostApprove(f); BtcUndo.Push(Scope, Tt("Start position", "Стартовая позиция"), delegate { BtcSpawnPick.HostAssign(f, was); }, null); }
                    st = Tt("asks for a point", "просит точку");
                }
                if (has)
                {
                    bx -= h;
                    if (Icon(new Rect(bx, row.y + h * 0.1f, h * 0.8f, h * 0.8f), BtcReplayIcons.Undo, Tt("Back to the vanilla start", "Вернуть ванильный старт"))) { Vector2 was = a; int f = s.Faction; BtcSpawnPick.HostAssign(f, null); BtcUndo.Push(Scope, Tt("Start position", "Стартовая позиция"), delegate { BtcSpawnPick.HostAssign(f, was); }, null); }
                }
                GUI.Label(new Rect(row.x + fs * 1.9f, row.y, bx - row.x - fs * 2f, h * 0.6f), s.Names, _card);
                GUI.Label(new Rect(row.x + fs * 1.9f, row.y + h * 0.5f, bx - row.x - fs * 2f, h * 0.5f), st, _dim);
                if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition) && e.mousePosition.x < bx)
                {
                    _spawnSel = sel ? -1 : s.Faction;
                    BtcSfx.Click();
                    e.Use();
                }
                y += h + 2f;
            }
            y += fs * 0.3f;
            // the map with its start points
            Texture2D tex; int minX, minZ, pw, ph; List<float[]> marks;
            if (!BtcSymmetry.SpawnPreview(out tex, out minX, out minZ, out pw, out ph, out marks))
            {
                GUI.Label(new Rect(0f, y, w, fs * 2.4f), Tt("No map preview yet (the map's heightmap is loading).", "Превью карты пока нет (грузится карта высот)."), _wrap);
                return y + fs * 2.6f;
            }
            float sc = Mathf.Min(w / pw, (w * 1.2f) / ph);
            Rect r = new Rect((w - pw * sc) * 0.5f, y, pw * sc, ph * sc);
            Fill(r, new Color(0f, 0f, 0f, 0.4f));
            BtcImg.Draw(r, tex, ScaleMode.StretchToFill, true);
            float ds = fs * 0.75f;
            for (int i = 0; i < marks.Count; i++)
            {
                float[] mk = marks[i];
                if (mk[2] != 1f) continue;
                Vector2 sp = MarkPos(r, mk[0], mk[1], minX, minZ, pw, ph);
                Rect dr = new Rect(sp.x - ds * 0.5f, sp.y - ds * 0.5f, ds, ds);
                bool near = _spawnSel >= 0 && (sp - e.mousePosition).sqrMagnitude < fs * fs * 1.4f;
                Fill(dr, near ? Color.white : new Color(1f, 0.85f, 0.2f, 1f));
            }
            foreach (KeyValuePair<int, Vector2> kv in BtcSpawnPick.Assign)
            {
                Vector2 sp = MarkPos(r, kv.Value.x, kv.Value.y, minX, minZ, pw, ph);
                Rect fr = new Rect(sp.x - fs * 0.75f, sp.y - fs * 1.7f, fs * 1.5f, fs * 1.5f);
                Fill(new Rect(sp.x - 1f, sp.y - fs * 0.6f, 2f, fs * 0.6f), Color.white);
                DrawSprite(fr, FlagOf(kv.Key));
            }
            foreach (KeyValuePair<int, Vector2> kv in BtcSpawnPick.Requests)
            {
                Vector2 sp = MarkPos(r, kv.Value.x, kv.Value.y, minX, minZ, pw, ph);
                GUI.Label(new Rect(sp.x + fs * 0.4f, sp.y - fs * 0.8f, fs * 2f, fs * 1.4f), "?", _lbl);
            }
            if (_spawnSel >= 0 && e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                float[] best = null;
                float bd = fs * fs * 1.4f;
                for (int i = 0; i < marks.Count; i++)
                {
                    float[] mk = marks[i];
                    if (mk[2] != 1f) continue;
                    float d = (MarkPos(r, mk[0], mk[1], minX, minZ, pw, ph) - e.mousePosition).sqrMagnitude;
                    if (d < bd) { bd = d; best = mk; }
                }
                if (best != null)
                {
                    int f = _spawnSel;
                    Vector2 prev;
                    Vector2? was = BtcSpawnPick.Assign.TryGetValue(f, out prev) ? (Vector2?)prev : null;
                    BtcSpawnPick.HostAssign(f, new Vector2(best[0], best[1]));
                    BtcUndo.Push(Scope, Tt("Start position", "Стартовая позиция"), delegate { BtcSpawnPick.HostAssign(f, was); }, null);
                    BtcSfx.Ok();
                    _spawnSel = -1;
                }
                e.Use();
            }
            BtcReplayIcons.Hint(r, _spawnSel >= 0 ? Tt("Click a yellow start point", "Кликните по жёлтой стартовой точке") : Tt("Pick a player above, then a yellow start point. Original Conquest and Sandbox.", "Выберите игрока выше, затем жёлтую стартовую точку. Оригинальные Conquest и Sandbox."));
            return r.yMax + fs * 0.8f;
        }

        private static Vector2 MarkPos(Rect r, float x, float z, int minX, int minZ, int pw, int ph)
        {
            return new Vector2(r.x + (x - minX + 0.5f) / pw * r.width, r.yMax - (z - minZ + 0.5f) / ph * r.height);
        }

        private float Chips(float y, float w, int fs, int n, Func<int, string> label, Func<int, bool> on, Action<int> pick, bool locked)
        {
            Event e = Event.current;
            float cx = 0f, h = fs * 1.5f;
            for (int i = 0; i < n; i++)
            {
                string s = label(i) ?? "?";
                float cw = Mathf.Min(w, _lbl.CalcSize(new GUIContent(s)).x + fs * 1.2f);
                if (cx > 0f && cx + cw > w) { cx = 0f; y += h + fs * 0.25f; }
                Rect r = new Rect(cx, y, cw, h);
                bool sel = on(i);
                Fill(r, sel ? BtcMenu.AccentA(0.4f) : new Color(1f, 1f, 1f, r.Contains(e.mousePosition) ? 0.1f : 0.05f));
                GUI.Label(new Rect(r.x + fs * 0.6f, r.y, r.width, r.height), s, sel ? _lbl : _dim);
                if (!sel && !locked && BtcSfx.Btn(r, "", GUIStyle.none)) pick(i);
                cx += cw + fs * 0.3f;
            }
            return y + h + fs * 0.5f;
        }
    }
}
