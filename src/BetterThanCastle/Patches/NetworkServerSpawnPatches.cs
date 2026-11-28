using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Networking;

namespace BetterThanCastle.Patches
{
    // The game pools its networked objects. UNET clears a pooled object's netId on its next spawn only if it was marked for reset
    // (vanilla unspawn paths do that). An object that came back to the pool while it still held a client-side netId (spectator
    // snapshot world, mod resync / park paths) kept it: when the same game later hosted, NetworkServer.Spawn refused it ("Object
    // has non-zero netId ... for RawStone", every 5 s in a log of 2026-11-28) and the clients never saw those objects.
    // Local fix of a stale state only: a clean object (netId 0 or really spawned here) is not touched.
    [HarmonyPatch]
    internal static class NetworkServerStaleNetIdPatch
    {
        private static readonly MethodInfo MarkForReset = AccessTools.Method(typeof(NetworkIdentity), "MarkForReset");
        private static int _fixed;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (MethodInfo mi in typeof(NetworkServer).GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (mi.Name != "SpawnObject") continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(GameObject)) yield return mi;
            }
        }

        private static void Prefix(GameObject obj)
        {
            try
            {
                if (obj == null || MarkForReset == null) return;
                NetworkIdentity id = obj.GetComponent<NetworkIdentity>();
                if (id == null || id.isServer || id.netId.IsEmpty()) return;
                NetworkIdentity there;
                if (NetworkServer.objects.TryGetValue(id.netId, out there) && ReferenceEquals(there, id)) return;
                MarkForReset.Invoke(id, null);
                if (_fixed++ < 5) BtcLog.Warn("Net", "spawn: " + obj.name + " still held the old netId " + id.netId + ", reset before the spawn");
            }
            catch (Exception e) { BtcLog.Error("Hook", "NetworkServer.SpawnObject: " + e.Message); }
        }
    }
}
