using System;
using Brix.Engine;
using Brix.Network;
using Brix.UI.Builder.Menu;
using HarmonyLib;

namespace BetterThanCastle.Patches
{
    // Online tab join (BtcPresence) opens the vanilla waiting modal for its success/failure handling. Vanilla ConnectAsClient then
    // connects AGAIN to the custom-server address (Neo.multiplayerIP, default "0.0.0.0") whenever the custom-server field holds a
    // valid text, or to Neo.matchData: the join failed with "0.0.0.0 ... unspecified addresses". For a presence join the modal
    // keeps its signal wiring and connects to the presence address only.
    [HarmonyPatch(typeof(NetworkWaitingModalMenu), "ConnectAsClient")]
    internal static class WaitingModalPresenceJoinPatch
    {
        private static bool Prefix(NetworkWaitingModalMenu __instance)
        {
            string ip; int port;
            if (!BtcPresence.TakeModalJoin(out ip, out port)) return true;
            try
            {
                Traverse t = Traverse.Create(__instance);
                t.Field("_clientConnectedSelfConnection").SetValue(GameSignals.Connect(UNetManager.OnLocalPlayerReadySignal, Act(__instance, "OnJoinSuccess"), null));
                t.Field("_clientConnectFailedSelfConnection").SetValue(GameSignals.Connect(UNetManager.ClientConnectFailedSelf, Act(__instance, "OnFailure_ClientConnectFailedSelf"), null));
                t.Field("_clientDisconnectedSelfConnection").SetValue(GameSignals.Connect(UNetManager.Disconnected, Act(__instance, "OnFailure_ClientDisconnectedSelf"), null));
                if (ip != null) UNetManager.instance.ConnectToServer(ip, port);
            }
            catch (Exception e) { BtcLog.Error("Hook", "WaitingModal presence join: " + e.Message); }
            return false;
        }

        private static Action Act(object o, string name)
        {
            return (Action)Delegate.CreateDelegate(typeof(Action), o, AccessTools.Method(o.GetType(), name));
        }
    }
}
