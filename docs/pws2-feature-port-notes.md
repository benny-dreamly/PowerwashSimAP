# PowerWash Simulator 2 mod features — reverse-engineering notes for porting

Source: Ghidra analysis of the game's current `GameAssembly.dll` (IL2CPP). Addresses below are
from that analysis session; re-verify after game updates. Everything marked **verified** was read
directly from the decompilation; **open questions** are flagged at the end.

---

## 1. AP save-slot isolation

Goal: AP sessions play on a save slot the player's normal save never touches (PWS2 uses slot 9,
which the in-game slot UI doesn't offer).

### Functions and what they do

| Function | What it does |
|---|---|
| `PWS.SaveManager.LoadSlot(byte slotIndex, bool force)` | **The real slot switch (verified).** Writes `m_currentSlot = slotIndex`, then calls `LoadPlayerData(slotIndex)` and awaits it, then assigns the loaded `PlayerSaveData` into `_PlayerSave_k__BackingField`. If `m_currentSlot == slotIndex && !force` it no-ops without loading. Returns `Task<PlayerSaveData>`. |
| `PWS.SaveManager.LoadPlayerData(uint, CancellationToken)` | Loads the slot's `PlayerSaveData` **and returns it as the task result — it never assigns anything**. Calling this without consuming/assigning the result leaves the game running on the previously-active save. (This is the trap: pinning the slot number and calling LoadPlayerData does NOT switch saves.) |
| `PWS.GameStateManager.CurrentPlayerSaveData` | Returns `SaveManager`'s active `PlayerSaveData` — everything in the game reads ownership/progression through this, so once `LoadSlot` completes, the game is genuinely "in" that slot. |
| `SaveManager.m_currentSlot` (field) | The active slot byte; what `LoadSlot` compares and writes. |

### Behavior to implement

1. On connect (title screen, never in a job — connecting is only possible from the title screen,
   which is inherently a safe point): read `m_currentSlot` as the player's main slot, then call
   `LoadSlot(AP_SLOT, force: true)`. `force: true` matters for reconnecting after a game restart,
   because the game boots with its own selected slot and we want the AP slot's data loaded and
   active even if they match.
2. On disconnect: `LoadSlot(mainSlot, force: true)` to hand the player back their save.
3. Quitting while connected: do nothing — leave the AP slot active so the game's quit-time save
   flushes session progress into the AP slot. Next launch boots into the slot the game itself
   selects; reconnecting re-activates the AP slot.
4. Fire-and-forget is fine for the returned task: `LoadSlot` itself does the assignment when it
   completes (same as the game's own boot path).

### Open questions
- Which boot/sign-in path calls `LoadSlot` at startup (direct callers weren't indexed by Ghidra;
  likely the sign-in/initialization flow). Not required for the patch, but worth confirming that
  boot-time loading also runs through `LoadSlot` so a `force` reload is consistent.
- How many slots the vanilla UI exposes (PWS2's mod uses an out-of-UI slot number; PWS1 should use
  the same trick).

---

## 2. Washer ownership gate (shop-equipment shuffle)

Goal: with the option on, a washer counts as *usable/owned* exactly when its `"{washer} Unlock"`
item has arrived from Archipelago — vanilla ownership (unlocking/buying it in this save) is
neither required nor sufficient.

### The ownership model is two layers

| Function | What it does |
|---|---|
| `PWS.PlayerSaveData.IsEquipmentUnlocked(int uniqueId)` @ `1809f47f0` | **The save-data layer (verified).** Checks the equipment save data for `uniqueId`. This is the gate everything routes through. |
| `PWS.GameStateManager.IsEquipmentUnlocked(...)` @ `1808d5c40` | **The game-state layer (verified).** Calls the save-data layer internally, plus extra checks. Used by everything the player can *configure*. |
| `PWS.BaseEquipmentData.CheckItemOwned()` | Equipment instance asks "am I owned": `GameStateManager.CurrentPlayerSaveData.IsEquipmentUnlocked(m_uniqueId)` (verified). |
| `PWS.ShopContent.IsBuyable()` @ `18076c420` | Shop buyability: consults `PlayerSaveData.IsEquipmentUnlocked` and `BaseAttachmentData.IsCompatiblePowerWasherUnlocked` (verified), plus `ForSale`/`Price`/`AreDependenciesMet`/`CheckDlcEntitlement` on `ShopContent`. |
| `PWS.BaseEquipmentData.Unlock()` | The game's own grant path: `PlayerSaveData.GetEquipmentSaveData(uniqueId, true)`. |
| `PWS.BaseEquipmentData.m_uniqueId` | The int id an AP item name must be mapped to (names are localization keys via `get_NameLocalizationKey`, not display strings). |

### Who calls the save-data gate (`PlayerSaveData.IsEquipmentUnlocked`) — verified caller list

- `ShopContent.IsBuyable` — shop buyability
- `BaseEquipmentData.CheckItemOwned` — item-owned checks
- `BaseAttachmentData.IsCompatiblePowerWasherUnlocked` — attachment compatibility
- `LoadoutView.PopulateNozzleList` — nozzle list population
- `CampaignSaveData.TryGetCurrentConfiguration`
- `PlayerSaveData.BuyEquipmentContent` / `UnlockEquipment` — **the purchase/grant flow itself**
- `GameStateManager.IsEquipmentUnlocked` (delegates to it)
- `CleaningLiquidSaveDataManager.AutoRefillOnStartIfPossible`

### Who calls the game-state gate (`GameStateManager.IsEquipmentUnlocked`) — verified caller list

- `ConfigurationManager.SetValidInitialConfiguration` / `SetChallengeInitialConfiguration` — the
  equipment configuration the player can set
- `UI.RadialMenuNozzles` / `RadialMenuExtensions` / `RadialMenuCleaningLiquids` `Initialize_Internal`
- `CampaignSaveData.ShouldTridentShowOnRadialWheel`, `OwnsExtraLongExtensionForPressureGun`
- `MultiplayerServerSaveData`'s `IsEquipmentUnlocked` lambda (multiplayer path)

### Behavior to patch

1. **Patch `PlayerSaveData.IsEquipmentUnlocked(int uniqueId)`** with an option-aware prefix:
   - option off, or not connected → run vanilla;
   - option on → return true iff the AP item mapped to `uniqueId` has been received; otherwise false.
   A single patch here propagates to every call site listed above, because the game-state layer
   delegates to the save-data layer.
2. **`uniqueId` → AP item mapping must come from data** (slot data like PWS2's `shop_items`, or a
   dump). The name on `BaseEquipmentData` is a localization key, so a curated/dumped mapping is
   needed; unmapped ids should defer to vanilla so unshuffled content stays playable.
3. **Watch the purchase flow:** `BuyEquipmentContent` consults the same gate. Decide the intended
   semantics for "item received but not purchased in this save" when Shop Checks are also enabled
   (PWS2 allows buying it to collect the check; the forced-true ownership must not make the game
   refuse the purchase).
4. **Interaction with the current `UnlockAllEquipmentPatch`** (patches
   `GameStateManager.IsEquipmentUnlocked` to always return true): that prefix runs on the outer
   layer and will nullify the shuffle gate for its 27 call sites (the whole equipment
   configuration UI). When the shuffle is enabled, that patch must be disabled/conditioned, or the
   gate needs to live on `GameStateManager.IsEquipmentUnlocked` instead of (or in addition to) the
   save-data layer.

---

## 3. Ladder gating (in-level equipment shuffle)

Goal: with the option on, in-level ladders can't be picked up until `"Ladder Unlock"` arrives.

### Functions and what they do (verified)

| Function | What it does |
|---|---|
| `PWS.PickableItem.CanInteract()` @ `180b343d0` | The interaction gate: returns the virtual `get_CanBeCarried` && !virtual `get_Obstructed`. |
| `PWS.Ladder` (subclasses `PickableItem`) | Overrides `get_CanBeCarried` (and `get_Obstructed`, `get_MaxPlayerDistance`, `get_ExtensionPosition` — ladders have extension state). Climbing behaviour is `PWS.Climbable`. |
| `PWS.PickableItemHandler.StartInteraction/EndInteraction/SetCarryingItem` | The actual pickup flow — alternative patch point. |
| `PWS.WashManager` / `PWS.States.PlayingState` | Not equipment, but the check-sending hooks for percent/objectsanity live here (`OnProgressChanged`, `get_CurrentProgress`, `ItemWashedCompletely`, `CompleteJob`; `GetLoadedWashTargets`, `OnSurfaceCompletelyCleaned`). |

### Behavior to patch

1. **Patch `PickableItem.CanInteract` with a concrete-type check**: only gate instances whose
   il2cpp type is exactly `Ladder`. `PickableItem` is also the base for carriable *furniture* —
   gating the whole class would lock every movable sofa.
2. PWS1 has **no scaffolding class** — scaffolds in levels are fixed `Climbable` geometry, not
   pickable equipment. Ladder is the only in-level equipment to gate, so the PWS2 multi-tier
   reach-band model collapses to a single Ladder tier.
3. Alternative patch point: `PickableItemHandler.StartInteraction` with the same type check,
   which also blocks VR/multiplayer interactions that may bypass `CanInteract` — worth a look if
   co-op is in scope.

---

## Open questions

1. PWS1's boot-time save loading (does it route through `LoadSlot`, and with what `force`?).
2. The full set of `PickableItem` subclasses (are there other equipment-like ones hiding under
   generic names?).
3. Multiplayer: `MultiplayerServerSaveData` consults the ownership gate too — the shuffle's
   behaviour in co-op needs a decision (PWS2's mod deliberately stays out of multiplayer).
4. Whether `ShopContent.IsBuyable` should stay vanilla under the shuffle (PWS2 replaces the shop's
   own state machine with an AP-driven one; the simplest PWS1 port gates ownership only and leaves
   buying vanilla — but then "received but not purchased" items interact with the buy flow as
   described in section 2).
