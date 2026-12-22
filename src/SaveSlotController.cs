#nullable enable
using System;
using PWS;

namespace PowerwashSimAP;

/// <summary>
/// Redirects Archipelago sessions to a dedicated save slot so the player's main save
/// is never written by an AP run. The switch goes through the game's own
/// SaveManager.LoadSlot(slotIndex, force) - verified against the binary, that method is
/// the real switch: it writes m_currentSlot, loads the slot's PlayerSaveData AND assigns
/// it as the active save (_PlayerSave_k__BackingField). Do not "simplify" this into
/// calling LoadPlayerData directly: that method only returns the loaded data and never
/// activates it, which leaves the game running on the boot slot's data.
///
/// Deliberately mirrors the PowerWash Simulator 2 mod's SaveSlotController behaviour:
/// - switching happens at connect time, which is always a safe point because connection
///   is only possible from the title screen;
/// - disconnect switches back to the slot that was active before the switch;
/// - quitting while connected leaves the AP slot active so the game's quit-time save
///   flushes session progress into it (the next launch boots into whatever slot the
///   game itself has selected).
/// </summary>
public static class SaveSlotController
{
    // PWS1 supports save slots 0..2 in its UI; 9 is out of the UI's reach, like the PWS2 mod.
    public const byte ApSlot = 9;

    private static bool _switched;
    private static byte _mainSlot;

    public static bool IsSwitched => _switched;

    public static void OnConnected()
    {
        if (_switched) return;
        try
        {
            var saveManager = GetSaveManager();
            if (saveManager == null)
            {
                Plugin.Log.LogWarning("[AP] SaveManager not available; playing on the current save slot.");
                return;
            }

            _mainSlot = saveManager.m_currentSlot;
            if (_mainSlot == ApSlot)
            {
                Plugin.Log.LogWarning("[AP] Current save slot is already the AP slot 9.");
            }

            // force: true so reconnecting after a quit actually loads the AP slot's data,
            // even if the game booted with that slot already selected.
            var task = saveManager.LoadSlot(ApSlot, true);
            _switched = true;
            Plugin.Log.LogInfo(
                $"[AP] Switched to AP save slot {ApSlot} (was {_mainSlot}; load started: {task != null}). " +
                "Your main save is not written while connected.");
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"[AP] Failed to switch to the AP save slot: {e}");
        }
    }

    public static void OnDisconnected()
    {
        if (!_switched) return;
        _switched = false;
        try
        {
            var saveManager = GetSaveManager();
            if (saveManager == null) return;
            var task = saveManager.LoadSlot(_mainSlot, true);
            Plugin.Log.LogInfo($"[AP] Switched back to the main save slot {_mainSlot} (started: {task != null}).");
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"[AP] Failed to switch back to the main save slot: {e}");
        }
    }

    private static SaveManager? GetSaveManager()
    {
        try { return SaveManager.Instance; }
        catch (Exception)
        {
            // Instance can throw before the singleton is registered.
            return UnityEngine.Object.FindObjectOfType<SaveManager>();
        }
    }
}
