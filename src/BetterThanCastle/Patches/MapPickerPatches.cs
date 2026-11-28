using System;
using System.Reflection;
using Brix.UI.Builder.Menu;
using HarmonyLib;

namespace BetterThanCastle.Patches
{
    /// <summary>
    /// The host opens the map library in the lobby (LobbyMenu.ToggleMapLibrary, too small to patch safely: Mono may inline it):
    /// with the Maps tab master switch on the library is closed again in the same call and the mod menu opens on the Maps tab.
    /// Off = vanilla. Local UI only; the pick itself goes through the vanilla selection calls (BtcMapCatalog.Apply).
    /// </summary>
    [HarmonyPatch(typeof(LobbyMenu), "OnToggleMapLibrary")]
    internal static class MapPickerOpenPatch
    {
        private static MethodInfo _set;
        private static bool _inside;

        private static void Postfix()
        {
            if (_inside) return;
            try
            {
                if (!LobbyMenu.IsMapLibrary || !LobbyMenu.IsHost || !BtcMapsTab.On) return;
                if (_set == null) _set = AccessTools.PropertySetter(typeof(LobbyMenu), "IsMapLibrary");
                if (_set == null) { BtcLog.Error("Hook", "LobbyMenu.IsMapLibrary setter not found: vanilla map library stays"); return; }
                _inside = true;
                try { _set.Invoke(null, new object[] { false }); }
                finally { _inside = false; }
                BtcMapCatalog.Load(false);   // maps downloaded or saved since the last look
                if (!ResourcePackManager.GoTab(BtcMapsTab.TabId)) { _inside = true; try { _set.Invoke(null, new object[] { true }); } finally { _inside = false; } return; }
                BtcSfx.Open();
            }
            catch (Exception e) { BtcLog.Error("Hook", "LobbyMenu.OnToggleMapLibrary: " + e.Message); }
        }
    }
}
