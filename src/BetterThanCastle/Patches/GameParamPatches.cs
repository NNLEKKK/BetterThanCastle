using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Brix.Assets;
using Brix.Game;
using HarmonyLib;

namespace BetterThanCastle.Patches
{
    /// <summary>GameParam.Map setter: BtcSpectate.KeepMap blocks map changes; map checksum via BtcLoadBoost.MapChecksum (cached hash).</summary>
    [HarmonyPatch(typeof(GameParam), "Map", MethodType.Setter)]
    internal static class GameParamSetMapPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Asset_Map value)
        {
            try { return !BtcSpectate.KeepMap(value); }
            catch (Exception e) { BtcLog.Error("Hook", "GameParam.set_Map: " + e); return true; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> src)
        {
            // vanilla: NetworkmapChecksum = Legitimizer.GenerateOneHashForAllFilesIn(value.path).hash;
            try
            {
                CodeMatcher cm = new CodeMatcher(src);
                cm.MatchForward(false,
                    new CodeMatch(i => i.opcode == OpCodes.Call && i.operand is System.Reflection.MethodInfo && ((System.Reflection.MethodInfo)i.operand).Name == "GenerateOneHashForAllFilesIn"),
                    new CodeMatch(i => i.opcode == OpCodes.Ldfld && i.operand is System.Reflection.FieldInfo && ((System.Reflection.FieldInfo)i.operand).Name == "hash"));
                if (cm.IsInvalid)
                {
                    BtcLog.Error("Hook", "GameParam.set_Map: GenerateOneHashForAllFilesIn pattern not found");
                    return src;
                }
                cm.SetOperandAndAdvance(AccessTools.Method(typeof(BtcLoadBoost), "MapChecksum"));
                cm.SetOpcodeAndAdvance(OpCodes.Nop);
                return cm.InstructionEnumeration();
            }
            catch (Exception e)
            {
                BtcLog.Error("Hook", "GameParam.set_Map transpiler: " + e);
                return src;
            }
        }
    }

    /// <summary>Max factions cap (spectator slot): BtcLobby.AdjCap.</summary>
    [HarmonyPatch(typeof(GameParam), "GetMaxFactions")]
    internal static class GameParamGetMaxFactionsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref int __result)
        {
            try { __result = BtcLobby.AdjCap(__result); }
            catch (Exception e) { BtcLog.Error("Hook", "GameParam.GetMaxFactions: " + e); }
        }
    }

    /// <summary>RefreshFactions: BtcLobby.OnFactionsRefreshed at the end (not on the vanilla early returns).</summary>
    [HarmonyPatch(typeof(GameParam), "RefreshFactions")]
    internal static class GameParamRefreshFactionsPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                Asset_Map map = GameParam.Map;
                if (map == null) return;
                if (map.IsNewGame() && GameParam.Gamemode == null) return;
                if (!map.IsNewGame() && BtcLobby.Active) SaveFlags(map);
                BtcLobby.OnFactionsRefreshed();
            }
            catch (Exception e) { BtcLog.Error("Hook", "GameParam.RefreshFactions: " + e); }
        }

        // a saved game lists its factions with the vanilla icon of the faction name (Faction.IconKeyMap): our extra colours
        // (Purple, Pink, Cyan, Rainbow) showed a vanilla flag; same order as vanilla (assigned metas)
        private static void SaveFlags(Asset_Map map)
        {
            GameParam.FactionInfo[] infos = GameParam.CurrentFactionInfos;
            Faction.FactionMeta[] metas = map.Disk_ReadFactionMeta();
            if (infos == null || metas == null) return;
            int n = 0;
            for (int i = 0; i < metas.Length && n < infos.Length; i++)
            {
                if (!metas[i].assigned) continue;
                CrystalVisuals.CrystalColorEnum crystal;
                UnityEngine.Sprite flag;
                if (BtcLobby.ExtraVisuals(metas[i].name, out crystal, out flag) && flag != null && infos[n] != null) infos[n].Icon = flag;
                n++;
            }
        }
    }

    /// <summary>Saved game in the BC lobby: any player may take any saved faction, several players per faction (vanilla: one
    /// player per saved colour, the picker greyed the taken ones). The host CmdSetFaction already accepts anything for a save.</summary>
    [HarmonyPatch(typeof(GameParam), "IsFactionAssignable")]
    internal static class GameParamSaveFactionAssignablePatch
    {
        internal static bool Free(int dst)
        {
            Asset_Map map = GameParam.Map;
            if (!BtcLobby.Active || map == null || map.IsNewGame()) return false;
            GameParam.FactionInfo[] infos = GameParam.CurrentFactionInfos;
            return dst >= 0 && infos != null && dst < infos.Length;
        }

        private static void Postfix(int dstGroup, ref bool __result)
        {
            if (__result) return;
            try { if (Free(dstGroup)) __result = true; }
            catch (Exception e) { BtcLog.Error("Hook", "GameParam.IsFactionAssignable: " + e.Message); }
        }
    }

    /// <summary>Same rule for the host check: two players on one saved faction are valid, so FixFactions does not move them.</summary>
    [HarmonyPatch(typeof(GameParam), "AreFactionsValid")]
    internal static class GameParamSaveFactionsValidPatch
    {
        private static void Postfix(ref bool __result)
        {
            if (__result) return;
            try
            {
                if (!GameParamSaveFactionAssignablePatch.Free(0)) return;
                int count = GameParam.CurrentFactionInfos.Length;
                foreach (Brix.Network.LobbyPlayer p in Brix.Network.UNetManager.instance.LobbyPlayerList)
                    if (p != null && (p.factionNumber < 0 || p.factionNumber >= count)) return;
                __result = true;
            }
            catch (Exception e) { BtcLog.Error("Hook", "GameParam.AreFactionsValid: " + e.Message); }
        }
    }
}
