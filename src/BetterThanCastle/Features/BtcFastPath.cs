using System;
using System.Collections.Generic;
using System.Threading;
using Brix.Engine;
using Brix.Game.AI;
using Brix.Pathfinding;
using Brix.Utils;
using HarmonyLib;
using UnityEngine;

namespace BetterThanCastle
{
    // Rule mov.fastPath (host): faster route search, same graph and same costs as vanilla.
    // 1) Search core (every PathSearch with a priority queue): own binary heap; with requeueing on, vanilla pushed a node again when a
    //    cheaper way to it was found but left the old heap entry in, so the node was expanded twice (siblings, presence tests, budget).
    //    Stale entries are now skipped on pop (a requeued link only gets a strictly lower weight, so weight < pushed weight = stale).
    // 2) Group routes: units of one order search the same destination each on its own. A request whose origin is near a request
    //    already in flight to the same place waits for it, then joins its route at the first common coarse block (origin -> parents ->
    //    leader route), the fine nodes of the joined part are re-checked with the unit's own evaluator. Improve + unroll stay per unit.
    // 3) LocationAccepter: the goal position is read once per frame (vanilla read Location.Position for every visited node).
    internal static class BtcFastPath
    {
        private static int _idx = -2;
        private static int _mainThread = -1;

        public static void AddRows()
        {
            BtcGameplay.Add("mov.fastPath", "mov", "Fast route search", "Быстрый поиск путей", 1f, 0f, 1f, 1f, true, "Route search does less work: no node is searched twice, and units sent together to one place share one route search instead of each searching the whole map again. Same routes as before, far less lag with big groups.", "Поиск путей делает меньше работы: ни одна клетка не проверяется дважды, а юниты, посланные вместе в одно место, используют один общий поиск вместо того, чтобы каждый заново искал по всей карте. Пути те же, лагов с большими группами гораздо меньше.");
        }

        public static bool On
        {
            get
            {
                if (_idx == -2) _idx = BtcGameplay.Idx("mov.fastPath");
                float[] e = BtcGameplay.E;
                return _idx >= 0 && e != null && _idx < e.Length && e[_idx] > 0.5f;
            }
        }

        internal static bool MainThread
        {
            get
            {
                int id = Thread.CurrentThread.ManagedThreadId;
                if (_mainThread < 0) _mainThread = id;   // first call comes from the Unity main thread (Start of a search in a game tick)
                return id == _mainThread;
            }
        }

        internal static void InitMainThread() { _mainThread = Thread.CurrentThread.ManagedThreadId; }

#if DEV
        internal static int StatPops, StatStale, StatJoin, StatJoinFail, StatWait, StatStore;
        private static float _statNext;

        internal static void StatTick()
        {
            float t = Time.realtimeSinceStartup;
            if (t < _statNext) return;
            if (_statNext > 0f && (StatPops | StatJoin | StatWait) != 0)
                BtcLog.Info("FastPath", "30 s: pops " + StatPops + " stale " + StatStale + " join " + StatJoin + " joinFail " + StatJoinFail + " waits " + StatWait + " stored " + StatStore);
            StatPops = StatStale = StatJoin = StatJoinFail = StatWait = StatStore = 0;
            _statNext = t + 30f;
        }
#endif

        // ---------------------------------------------------------------- search core

        internal sealed class Core
        {
            public bool Active;
            public PathPriorityQueue Queue;
            public int Count;
            public int[] Prio = new int[64];
            public int[] W = new int[64];
            public PathLink[] Link = new PathLink[64];

            public void Clear()
            {
                for (int i = 0; i < Count; i++) Link[i] = null;
                Count = 0;
            }

            public void Push(PathLink link)
            {
                if (Count == Prio.Length)
                {
                    int n = Count * 2;
                    Array.Resize(ref Prio, n);
                    Array.Resize(ref W, n);
                    Array.Resize(ref Link, n);
                }
                int p = Queue.Evaluate(link), w = link.weight;
                int i = Count++;
                // sift up; ties go above older entries like the vanilla heap (<=), newest first on flat ground
                while (i > 0)
                {
                    int up = (i - 1) >> 1;
                    if (p > Prio[up]) break;
                    Prio[i] = Prio[up]; W[i] = W[up]; Link[i] = Link[up];
                    i = up;
                }
                Prio[i] = p; W[i] = w; Link[i] = link;
            }

            public PathLink Pop(out int w)
            {
                PathLink top = Link[0];
                w = W[0];
                int last = --Count;
                int lp = Prio[last], lw = W[last];
                PathLink ll = Link[last];
                Link[last] = null;
                if (last > 0)
                {
                    int i = 0;
                    while (true)
                    {
                        int c = 2 * i + 1;
                        if (c >= last) break;
                        if (c + 1 < last && Prio[c + 1] < Prio[c]) c++;
                        if (Prio[c] >= lp) break;
                        Prio[i] = Prio[c]; W[i] = W[c]; Link[i] = Link[c];
                        i = c;
                    }
                    Prio[i] = lp; W[i] = lw; Link[i] = ll;
                }
                return top;
            }
        }

        private static readonly Dictionary<PathSearch, Core> Cores = new Dictionary<PathSearch, Core>();
        private static PathSearch _lastSearch;
        private static Core _lastCore;
        internal static readonly AccessTools.FieldRef<PathSearch, PathLink> FSource = AccessTools.FieldRefAccess<PathSearch, PathLink>("Source");

        internal static Core CoreOf(PathSearch s, bool create)
        {
            if (ReferenceEquals(s, _lastSearch)) return _lastCore;
            Core c;
            if (!Cores.TryGetValue(s, out c))
            {
                if (!create) return null;
                c = new Core();
                Cores[s] = c;
            }
            _lastSearch = s;
            _lastCore = c;
            return c;
        }

        internal static bool Usable(PathSearch s) { return s.Queue is PathPriorityQueue && On && MainThread; }

        internal static void Deactivate(PathSearch s)
        {
            Core old = CoreOf(s, false);
            if (old != null) { old.Active = false; old.Clear(); }
        }

        /// <summary>Replaces the vanilla PathSearch.Start body (caller checked Usable).</summary>
        internal static void Start(PathSearch s, PathLink source)
        {
            Core c = CoreOf(s, true);
            c.Clear();
            c.Active = true;
            c.Queue = (PathPriorityQueue)s.Queue;
            FSource(s) = source;
            c.Push(source);
            s.Searched.Add(source.head.Node, source);
        }

        internal static bool MoveNext(PathSearch s, Core c)
        {
            if (!c.Queue.Empty)   // someone used the vanilla queue directly: take its entries over
                while (!c.Queue.Empty) c.Push(c.Queue.Dequeue());
            bool requeue = (s.Flags & PathSearchFlags.AllowRequeueing) != 0;
            PathLink link = null;
            while (c.Count > 0)
            {
                int w;
                PathLink l = c.Pop(out w);
#if DEV
                StatPops++;
#endif
                if (requeue && l.weight < w)
                {
#if DEV
                    StatStale++;
#endif
                    continue;
                }
                link = l;
                break;
            }
            if (link == null) return false;
            s.LastVisited = link;
            if (s.Accepter.Visit(link, FSource(s))) return false;
            s.Builder.PushOuterPaths(link, s);
            s.Builder.ClearTmpPaths();
            return c.Count > 0 || !c.Queue.Empty;
        }

        internal static void Push(PathSearch s, Core c, PathBranch outerBranch, PathLink fromLink)
        {
            PathBuilder b = s.Builder;
            PathLink value;
            if (!s.Searched.TryGetValue(outerBranch.Node, out value))
            {
                b.GetPermanentPath(ref fromLink);
                PathLink link = ObjectPool<PathLink>.Reserve();
                link.Reset(b, outerBranch, fromLink);
                s.Searched.Add(link.head.Node, link);
                c.Push(link);
                return;
            }
            int num = b.ComputePathWeight(outerBranch, fromLink);
            if (num < value.weight)
            {
                b.GetPermanentPath(ref fromLink);
                int length = b.ComputePathLength(outerBranch, fromLink);
                value.Reset(outerBranch, fromLink, length, num);
                if ((s.Flags & PathSearchFlags.AllowRequeueing) != 0) c.Push(value);
            }
        }

        // ---------------------------------------------------------------- goal position cache (LocationAccepter)

        private static SearchPathRequest.LocationAccepter _goalOwner;
        private static Location _goalLoc;
        private static int _goalFrame = -1;
        private static XYZ _goal;

        internal static XYZ GoalOf(SearchPathRequest.LocationAccepter a)
        {
            int f = Time.frameCount;
            if (!ReferenceEquals(a, _goalOwner) || !ReferenceEquals(a.Location, _goalLoc) || f != _goalFrame)
            {
                _goalOwner = a;
                _goalLoc = a.Location;
                _goalFrame = f;
                _goal = XYZ.FromVector3(a.Location.Position);
            }
            return _goal;
        }

        // ---------------------------------------------------------------- group routes

        private const float RouteLife = 2.5f;      // a stored route serves later requests for this long
        private const float LeaderSilence = 0.6f;  // a leader that did not work for this long is dead (request dropped)
        private const float MaxWait = 4f;          // a follower never waits longer than this
        private const int NearOrigin = 24;         // followers wait only for a leader that starts this close (Manhattan voxels)
        private const int MaxChain = 1024;

        internal struct Key
        {
            public XYZ Dest;
            public int Obj, Flags, Lods;
            public Type LocType;

            public bool Same(ref Key k) { return Dest == k.Dest && Obj == k.Obj && Flags == k.Flags && Lods == k.Lods && LocType == k.LocType; }
        }

        private sealed class Route
        {
            public Key Key;
            public float Time;
            public int Count;
            public PathNode[] Nodes = new PathNode[64];
            public PathBranch[] Branches = new PathBranch[64];
        }

        private sealed class Flight
        {
            public Key Key;
            public SearchPathRequest Req;
            public XYZ Origin;
            public float Seen;
        }

        internal sealed class ReqState
        {
            public bool Valid;
            public Key Key;
            public float WaitStart;
            public bool Joined;
        }

        private static readonly Route[] Routes = new Route[32];
        private static int _routeNext;
        private static readonly List<Flight> Flights = new List<Flight>();
        private static readonly Dictionary<SearchPathRequest, ReqState> Reqs = new Dictionary<SearchPathRequest, ReqState>();
        private static readonly PathNode[] Anc = new PathNode[16];

        internal static void OnInitSearch(SearchPathRequest r)
        {
            ReqState st;
            if (!Reqs.TryGetValue(r, out st)) { st = new ReqState(); Reqs[r] = st; }
            st.Valid = false;
            st.Joined = false;
            st.WaitStart = -1f;
            _goalFrame = -1;   // the destination may have been moved by InitDestination
            DropFlight(r);
            if (!On || r.SearchAway || r.Search == null || !ReferenceEquals(r.Search, r.DirectSearch) || r.Location == null || r.Origin == null || !MainThread) return;
            st.Key.Dest = r.Destination;
            UnityEngine.Object o = r.Location.Object;
            st.Key.Obj = o != null ? o.GetInstanceID() : 0;
            st.Key.Flags = (r.Exact ? 1 : 0) | (r.CanClimb ? 2 : 0) | (r.CanWalkInForest ? 4 : 0) | (r.CanBreakVoxels ? 8 : 0) | (r.CareAboutResult ? 16 : 0);
            st.Key.Lods = r.LodCount;
            st.Key.LocType = r.Location.GetType();
            st.Valid = true;
        }

        /// <summary>Work prefix: true = skip vanilla Work with the given result (joined a route or waiting for a leader).</summary>
        internal static bool BeforeWork(SearchPathRequest r, out bool result)
        {
            result = false;
            ReqState st;
            if (!Reqs.TryGetValue(r, out st) || !st.Valid || r.Searched != 0 || !ReferenceEquals(r.Search, r.DirectSearch)) return false;
            float now = Time.time;
            if (TryJoin(r, st, now)) { result = true; r.Done = true; r.Searched = 1; st.Joined = true; return true; }
            Flight lead = null;
            XYZ org = r.Origin.RepresentativePosition;
            for (int i = Flights.Count - 1; i >= 0; i--)
            {
                Flight f = Flights[i];
                if (now - f.Seen > LeaderSilence || f.Req.Search == null) { Flights.RemoveAt(i); continue; }
                if (ReferenceEquals(f.Req, r) || !f.Key.Same(ref st.Key)) continue;
                if (XYZ.ManhattanMagnitude(f.Origin - org) > NearOrigin) continue;
                lead = f;
            }
            if (lead != null)
            {
                if (st.WaitStart < 0f) st.WaitStart = now;
                if (now - st.WaitStart < MaxWait)
                {
#if DEV
                    StatWait++;
#endif
                    return true;   // wait: not done, nothing searched
                }
            }
            Flights.Add(new Flight { Key = st.Key, Req = r, Origin = org, Seen = now });
            return false;
        }

        internal static void AfterWork(SearchPathRequest r, bool done)
        {
            ReqState st;
            if (!Reqs.TryGetValue(r, out st) || !st.Valid || st.Joined) return;
            for (int i = 0; i < Flights.Count; i++)
                if (ReferenceEquals(Flights[i].Req, r)) { Flights[i].Seen = Time.time; break; }
            if (!done) return;
            DropFlight(r);
            SearchPathRequest.ResultAccepter acc = r.Accepter as SearchPathRequest.ResultAccepter;
            if (acc != null && acc.Result != null) Store(st.Key, acc.Result);
        }

        private static void DropFlight(SearchPathRequest r)
        {
            for (int i = Flights.Count - 1; i >= 0; i--)
                if (ReferenceEquals(Flights[i].Req, r)) Flights.RemoveAt(i);
        }

        private static void Store(Key key, PathLink head)
        {
            int n = 0;
            for (PathLink l = head; l != null; l = l.tail) if (++n > MaxChain) return;
            if (n < 2) return;
            Route rt = null;
            for (int i = 0; i < Routes.Length; i++)
                if (Routes[i] != null && Routes[i].Key.Same(ref key)) { rt = Routes[i]; break; }
            if (rt == null)
            {
                rt = Routes[_routeNext] ?? (Routes[_routeNext] = new Route());
                _routeNext = (_routeNext + 1) % Routes.Length;
            }
            if (rt.Nodes.Length < n)
            {
                rt.Nodes = new PathNode[n * 2];
                rt.Branches = new PathBranch[n * 2];
            }
            for (int i = n; i < rt.Count; i++) { rt.Nodes[i] = null; rt.Branches[i] = default(PathBranch); }
            int k = n - 1;
            for (PathLink l = head; l != null; l = l.tail, k--)
            {
                rt.Nodes[k] = l.head.Node;
                rt.Branches[k] = l.head;
            }
            rt.Count = n;
            rt.Key = key;
            rt.Time = Time.time;
#if DEV
            StatStore++;
#endif
        }

        private static bool TryJoin(SearchPathRequest r, ReqState st, float now)
        {
            Route rt = null;
            for (int i = 0; i < Routes.Length; i++)
            {
                Route x = Routes[i];
                if (x != null && x.Count > 0 && now - x.Time <= RouteLife && x.Key.Same(ref st.Key)) { rt = x; break; }
            }
            if (rt == null) return false;
            PathLodBuilder b = r.Builder as PathLodBuilder;
            PathBranchEvaluator ev = r.Evaluator;
            SearchPathRequest.ResultAccepter acc = r.Accepter as SearchPathRequest.ResultAccepter;
            if (b == null || ev == null || acc == null || r.TerrainLod == null) return false;

            // origin and the parents vanilla would climb to (full blocks, within the builder's levels)
            int na = 0;
            PathNode a = r.Origin;
            Anc[na++] = a;
            while (na < Anc.Length)
            {
                PathNode p = a.ParentNode;
                if (p == null || p.IsEmpty || p.Lod > b.lodMax || !p.IsFull) break;
                Anc[na++] = p;
                a = p;
            }
            int join = -1, k = -1;
            for (int i = 0; i < na && join < 0; i++)
                for (int j = 0; j < rt.Count - 1; j++)
                    if (ReferenceEquals(rt.Nodes[j], Anc[i])) { join = j; k = i; break; }
            if (join < 0) { Clear(na); return false; }

            PathLink link = b.GetPath(new PathBranch(r.Origin, 0), null);
            for (int i = 1; i <= k; i++)
                link = b.GetPath(new PathBranch(Anc[i], Anc[i - 1].WeightToParent), link);
            for (int j = join + 1; j < rt.Count; j++)
            {
                PathBranch br = rt.Branches[j];
                PathNode n = br.Node;
                if (n.IsEmpty || n.Lod < b.lodMin || n.Lod > b.lodMax) { Fail(na); return false; }
                if (n.Lod == 0 && (!ReferenceEquals(r.TerrainLod.GetPathNode(n.RepresentativePosition), n) || !ev.CanCross(br))) { Fail(na); return false; }
                link = b.GetPath(br, link);
            }
            Clear(na);
            if (!acc.Visit(link, link)) { Fail(0); return false; }
#if DEV
            StatJoin++;
#endif
            return true;
        }

        private static void Fail(int na)
        {
            Clear(na);
#if DEV
            StatJoinFail++;
#endif
        }

        private static void Clear(int na) { for (int i = 0; i < na; i++) Anc[i] = null; }
    }
}

namespace BetterThanCastle.Patches
{
    [HarmonyPatch(typeof(PathSearch), "Start", new[] { typeof(PathLink) })]
    internal static class FastPathStartLinkPatch
    {
        private static bool Prefix(PathSearch __instance, PathLink source)
        {
            try
            {
                if (!BtcFastPath.Usable(__instance)) { BtcFastPath.Deactivate(__instance); return true; }
                PathLink s = ObjectPool<PathLink>.Reserve();
                s.Copy = source;
                BtcFastPath.Start(__instance, s);
                return false;
            }
            catch (Exception e) { BtcLog.Error("Hook", "PathSearch.Start: " + e.Message); return true; }
        }
    }

    [HarmonyPatch(typeof(PathSearch), "Start", new[] { typeof(PathNode) })]
    internal static class FastPathStartNodePatch
    {
        private static bool Prefix(PathSearch __instance, PathNode origin)
        {
            try
            {
                if (!BtcFastPath.Usable(__instance)) { BtcFastPath.Deactivate(__instance); return true; }
                PathLink s = ObjectPool<PathLink>.Reserve();
                s.Reset(origin);
                BtcFastPath.Start(__instance, s);
                return false;
            }
            catch (Exception e) { BtcLog.Error("Hook", "PathSearch.Start(node): " + e.Message); return true; }
        }
    }

    [HarmonyPatch(typeof(PathSearch), "MoveNext")]
    internal static class FastPathMoveNextPatch
    {
        private static bool Prefix(PathSearch __instance, ref bool __result)
        {
            BtcFastPath.Core c = BtcFastPath.CoreOf(__instance, false);
            if (c == null || !c.Active) return true;
            __result = BtcFastPath.MoveNext(__instance, c);
            return false;
        }
    }

    [HarmonyPatch(typeof(PathSearch), "Push")]
    internal static class FastPathPushPatch
    {
        private static bool Prefix(PathSearch __instance, PathBranch outerBranch, PathLink fromLink)
        {
            BtcFastPath.Core c = BtcFastPath.CoreOf(__instance, false);
            if (c == null || !c.Active) return true;
            BtcFastPath.Push(__instance, c, outerBranch, fromLink);
            return false;
        }
    }

    [HarmonyPatch(typeof(PathSearch), "Clear")]
    internal static class FastPathClearPatch
    {
        private static void Prefix(PathSearch __instance)
        {
            BtcFastPath.Core c = BtcFastPath.CoreOf(__instance, false);
            if (c != null) c.Clear();
        }
    }

    [HarmonyPatch(typeof(SearchPathRequest.LocationAccepter), "Visit")]
    internal static class FastPathAccepterVisitPatch
    {
        private static bool Prefix(SearchPathRequest.LocationAccepter __instance, PathLink link, ref bool __result)
        {
            if (!BtcFastPath.On || !BtcFastPath.MainThread) return true;
            try
            {
                PathNode node = link.head.Node;
                if (node.Lod == 0 && __instance.Location.TargetReached(__instance.Source, node.RepresentativePosition.ToVector3()))
                {
                    __instance.Result = link;
                    __result = true;
                    return false;
                }
                int num = XYZ.ManhattanMagnitude(node.RepresentativePosition - BtcFastPath.GoalOf(__instance));
                if (__instance.BestVisited == null || __instance.BestDistance > num)
                {
                    __instance.BestVisited = link;
                    __instance.BestDistance = num;
                }
                __result = false;
                return false;
            }
            catch (Exception e) { BtcLog.Error("Hook", "LocationAccepter.Visit: " + e.Message); return true; }
        }
    }

    [HarmonyPatch(typeof(SearchPathRequest), "InitSearch")]
    internal static class FastPathInitSearchPatch
    {
        private static void Postfix(SearchPathRequest __instance)
        {
            try { BtcFastPath.OnInitSearch(__instance); }
            catch (Exception e) { BtcLog.Error("Hook", "SearchPathRequest.InitSearch fastPath: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(SearchPathRequest), "Work")]
    internal static class FastPathWorkPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(SearchPathRequest __instance, ref bool __result)
        {
            try
            {
#if DEV
                BtcFastPath.StatTick();
#endif
                bool res;
                if (!BtcFastPath.BeforeWork(__instance, out res)) return true;
                __result = res;
                return false;
            }
            catch (Exception e) { BtcLog.Error("Hook", "SearchPathRequest.Work fastPath: " + e.Message); return true; }
        }

        private static void Postfix(SearchPathRequest __instance, bool __result)
        {
            try { BtcFastPath.AfterWork(__instance, __result); }
            catch (Exception e) { BtcLog.Error("Hook", "SearchPathRequest.Work fastPath post: " + e.Message); }
        }
    }
}
