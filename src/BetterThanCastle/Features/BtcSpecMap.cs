using System;
using System.Reflection;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.Components;
using Brix.UI;
using HarmonyLib;
using UnityEngine;

namespace BetterThanCastle
{
    /// <summary>
    /// Spectator minimap and health bars: vanilla draws the units of the own / allied / enemy observer sets of UIGameObserver, picked by the
    /// relations to the local faction. The spectator faction has no relations, every unit fell through all three sets and the
    /// minimap showed nobody. For a spectator the enemy set takes every unit that is not his own, filled once from the scene.
    /// Local only (no net).
    /// </summary>
    internal static class BtcSpecMap
    {
        private static object _done;
        private static FieldInfo _condition;

        internal static void Check()
        {
            object obs = UIGameObserver.enemyBricktrons;
            if (obs == null || ReferenceEquals(obs, _done)) return;
            User u = User.LocalUser;
            if (u == null || u.faction == null || !u.faction.IsSpectator) return;
            _done = obs;
            if (_condition == null) _condition = AccessTools.Field(typeof(UIGameObserver.Observer<Labor>), "condition");
            if (_condition == null) { BtcLog.Error("Spec", "minimap: Observer.condition not found"); return; }
            _condition.SetValue(obs, new Predicate<Labor>(l => l != null && l.GetComponent<AffiliationComponent>() != null && !Affiliation.BelongsToMe(l.gameObject)));
            int n = BtcSpectate.ResyncOne(obs, UnityEngine.Object.FindObjectsOfType<Labor>());
            BtcLog.Info("Spec", "spectator: every unit shown on the minimap and enemy HUD (" + n + " now)");
        }
    }
}

namespace BetterThanCastle.Patches
{
    [HarmonyPatch(typeof(MiniMap), "UpdateBricktrons")]
    internal static class SpecMapMiniMapPatch
    {
        private static void Prefix()
        {
            try { BtcSpecMap.Check(); }
            catch (Exception e) { BtcLog.Error("Hook", "MiniMap.UpdateBricktrons spectator: " + e.Message); }
        }
    }
}
