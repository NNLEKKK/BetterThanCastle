using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine.Events;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace BetterThanCastle.Patches
{
    // A destroyed lobby player can stay subscribed to SceneManager.sceneLoaded: at the next scene load its handler threw a
    // NullReferenceException (get_isLocalPlayer on a dead object, seen at every match start in 2026-11-28 logs). An exception in a
    // multicast event stops the whole invocation, so every sceneLoaded handler after it did not run either. Dead ones are
    // unsubscribed and skipped, and nothing thrown here leaves the handler. Local only.
    [HarmonyPatch(typeof(NetworkLobbyPlayer), "OnSceneLoaded")]
    internal static class LobbyPlayerDeadSceneHandlerPatch
    {
        private static readonly MethodInfo Target = AccessTools.Method(typeof(NetworkLobbyPlayer), "OnSceneLoaded");
        private static int _logged;

        private static bool Prefix(NetworkLobbyPlayer __instance)
        {
            if (__instance != null) return true;   // Unity null: the object is destroyed
            try
            {
                if (!ReferenceEquals(__instance, null) && Target != null)
                    SceneManager.sceneLoaded -= (UnityAction<Scene, LoadSceneMode>)Delegate.CreateDelegate(typeof(UnityAction<Scene, LoadSceneMode>), __instance, Target);
                if (_logged++ < 3) BtcLog.Info("Net", "dead lobby player unsubscribed from sceneLoaded");
            }
            catch (Exception e) { BtcLog.Warn("Net", "dead lobby player unsubscribe: " + e.Message); }
            return false;
        }

        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null && _logged++ < 3) BtcLog.Warn("Net", "lobby player OnSceneLoaded threw (swallowed, other scene handlers still run): " + __exception.Message);
            return null;
        }
    }
}
