#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using PWS;
using static PowerwashSimAP.Plugin;

namespace PowerwashSimAP.Patches;

/// <summary>
/// Shop Equipment Shuffle (experimental): while connected with the option enabled, a washer
/// counts as owned exactly when its "{washer} Unlock" item has been received from
/// Archipelago - vanilla ownership (unlocking it in this save) is neither required nor
/// sufficient, mirroring the PowerWash Simulator 2 mod's ConfigurationManager.IsOwned patch.
///
/// The game's ownership gate is PWS.PlayerSaveData.IsEquipmentUnlocked(uniqueId) (verified:
/// BaseEquipmentData.CheckItemOwned routes through it, and it feeds ShopContent.IsBuyable
/// and the equipment selection). The uniqueId -> AP item mapping comes from slot data
/// ("shop_equipment": [{"unique_id": N, "item_name": "..."}]); ids absent from the mapping
/// are left to the vanilla check so unshuffled content stays playable.
/// </summary>
public static class ShopEquipmentPatch
{
    [HarmonyPatch(typeof(PlayerSaveData), nameof(PlayerSaveData.IsEquipmentUnlocked))]
    public static class IsEquipmentUnlockedPatch
    {
        public static bool Prefix(PlayerSaveData __instance, ref bool __result, int uniqueId)
        {
            try
            {
                if (!ApDirtClient.ShopEquipmentShuffle || !ApDirtClient.IsConnected()) return true;
                if (!ApDirtClient.TryGetEquipmentItemName(uniqueId, out var itemName)) return true;
                __result = ApDirtClient.IsItemUnlocked(itemName);
                return false; // skip original
            }
            catch (Exception e)
            {
                Log.LogError($"[AP] IsEquipmentUnlocked patch failed: {e}");
                return true;
            }
        }
    }
}
