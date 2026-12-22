using HarmonyLib;
using PWS;

namespace PowerwashSimAP.Patches;

public static class LevelContinuePatch
{
    [HarmonyPatch(typeof(SaveManager), "CleanUpModeProgressRequired"), HarmonyPostfix]
    public static void ContinueLater(ref bool __result)
    {
        __result = false;
    }
}