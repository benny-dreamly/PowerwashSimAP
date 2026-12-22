#nullable enable
using System;
using HarmonyLib;
using PWS;
using static PowerwashSimAP.Plugin;

namespace PowerwashSimAP.Patches;

/// <summary>
/// Equipment Shuffle (experimental): while connected with the option enabled, in-level
/// ladders cannot be picked up until the "Ladder Unlock" item has been received.
///
/// Scope matters here: PickableItem is the base for carriable furniture too, so the patch
/// checks the concrete il2cpp type and only gates Ladder instances. PWS1 has no scaffolding
/// class (level scaffolds are fixed Climbable geometry), so ladders are the only in-level
/// equipment to gate.
/// </summary>
public static class EquipmentPatch
{
    [HarmonyPatch(typeof(PickableItem), nameof(PickableItem.CanInteract))]
    public static class PickableItemCanInteractPatch
    {
        public static bool Prefix(PickableItem __instance, ref bool __result)
        {
            try
            {
                if (!ApDirtClient.EquipmentShuffle || !ApDirtClient.IsConnected()) return true;
                var typeName = __instance.GetIl2CppType().Name;
                if (typeName != "Ladder") return true;
                if (ApDirtClient.IsLadderUnlocked()) return true;
                Log.LogInfo("[AP] Ladder locked until Ladder Unlock is received.");
                __result = false;
                return false; // skip original
            }
            catch (Exception e)
            {
                Log.LogError($"[AP] PickableItem.CanInteract patch failed: {e}");
                return true;
            }
        }
    }
}
