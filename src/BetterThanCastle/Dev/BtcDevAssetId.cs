#if DEV
using System;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace BetterThanCastle
{
    /// <summary>DEV: cmd "assetid [hex,...]": names of loaded NetworkIdentity prefabs by assetId ("Failed to spawn server object").</summary>
    internal static class BtcDevAssetId
    {
        internal static void Run(string[] p)
        {
            string want = p.Length > 1 ? p[1].ToLowerInvariant() : "";
            StringBuilder sb = new StringBuilder();
            int n = 0;
            foreach (NetworkIdentity id in Resources.FindObjectsOfTypeAll<NetworkIdentity>())
            {
                if (id == null) continue;
                string h = id.assetId.ToString();
                if (want.Length > 0 && want.IndexOf(h, StringComparison.Ordinal) < 0) continue;
                bool prefab = id.gameObject.scene.name == null;
                sb.Append(h).Append(' ').Append(id.gameObject.name).Append(prefab ? " (prefab)" : " (scene)").Append(" | ");
                if (++n > 40) break;
            }
            bool reg = false;
            try { foreach (NetworkHash128 k in ClientScene.prefabs.Keys) if (want.Length > 0 && want.IndexOf(k.ToString(), StringComparison.Ordinal) >= 0) reg = true; } catch (Exception) { }
            BtcLog.Info("AssetId", "found " + n + " registeredPrefab=" + reg + ": " + sb);
        }
    }
}
#endif
