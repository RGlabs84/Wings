using System;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;

namespace WingsoftheValkyrie
{
    /// <summary>
    /// AzuExtendedPlayerInventory draws an item in the slot whose Humanoid field holds it (each
    /// slot's Get), but decides what an item MAY sit in by its type (each slot's Valid). Wings
    /// worn as a trinket are Shoulder-typed, so by its own reckoning they are sitting in a cell
    /// they are not valid for. Two things follow from that, verified against 2.5.0 and 2.5.1:
    ///
    ///  - Its layout repair (InventoryHealth.FixHiddenItems, run whenever its slot layout is
    ///    rebuilt: a slot added or removed, a quick-slot count changed) relocates such items --
    ///    onto the ground when the bag is full. The player's worn wings, on the floor.
    ///  - Its drop router refuses any drag onto its trinket cell, after its own drag-start
    ///    prefix has already unequipped the item being dragged.
    ///
    /// One postfix on its public API.SlotValidates makes the two agree: the wings validate for
    /// the trinket cell exactly when this mod would put them there. A prefix on the vanilla grid
    /// drop then reads which of its cells the wings were dropped on, so a drag onto the trinket
    /// cell or the back cell is honoured as the player's choice rather than left to memory.
    ///
    /// Everything binds at runtime by name, only when the plugin is present, and every lookup is
    /// allowed to fail: nothing here references its assembly at compile time, and a future
    /// version that renames the API simply leaves this switched off with a line in the log.
    /// </summary>
    internal static class AzuEpiCompat
    {
        public const string Guid = "Azumatt.AzuExtendedPlayerInventory";

        private const string TrinketSlotName = "$azu_epi_trinket";
        private const string BackSlotName = "$azu_epi_shoulder";

        // AzuEPI.API.TryGetSlotIndexByName(string, out int, bool) and
        // AzuEPI.API.TryGetSlotIndexAtGridPos(Inventory, Vector2i, out int).
        private static MethodInfo _tryGetSlotIndexByName;
        private static MethodInfo _tryGetSlotIndexAtGridPos;

        public static bool Active { get; private set; }

        public static void Init(Harmony harmony)
        {
            if (harmony == null || !Chainloader.PluginInfos.ContainsKey(Guid)) return;

            try
            {
                Type api = AccessTools.TypeByName("AzuEPI.API");
                MethodInfo slotValidates = api == null ? null
                    : AccessTools.Method(api, "SlotValidates", new[] { typeof(int), typeof(ItemDrop.ItemData) });
                _tryGetSlotIndexByName = api == null ? null
                    : AccessTools.Method(api, "TryGetSlotIndexByName", new[] { typeof(string), typeof(int).MakeByRefType(), typeof(bool) });
                _tryGetSlotIndexAtGridPos = api == null ? null
                    : AccessTools.Method(api, "TryGetSlotIndexAtGridPos", new[] { typeof(Inventory), typeof(Vector2i), typeof(int).MakeByRefType() });

                if (slotValidates == null || _tryGetSlotIndexByName == null)
                {
                    Log.LogWarning("AzuExtendedPlayerInventory is loaded but its slot API is not the one this build knows (2.5.x), so the wings' trinket-slot compatibility is off. Its layout repair may move wings worn as a trinket out of its trinket cell.");
                    return;
                }

                harmony.Patch(slotValidates, postfix: new HarmonyMethod(typeof(AzuEpiCompat), nameof(SlotValidatesPostfix)));

                MethodInfo dropItem = AccessTools.Method(typeof(InventoryGrid), "DropItem",
                    new[] { typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int), typeof(Vector2i) });
                if (_tryGetSlotIndexAtGridPos != null && dropItem != null)
                {
                    // Low priority so it runs after AzuEPI's own validation prefix and can see,
                    // through __runOriginal, whether the drop was refused.
                    harmony.Patch(dropItem,
                        prefix: new HarmonyMethod(typeof(AzuEpiCompat), nameof(DropItemPrefix)) { priority = Priority.Low },
                        postfix: new HarmonyMethod(typeof(AzuEpiCompat), nameof(DropItemPostfix)));
                }

                Active = true;
                Log.LogInfo("AzuExtendedPlayerInventory found: its trinket cell takes the wings whenever WingsSlot allows it, and a drag onto its trinket or back cell chooses the slot.");
            }
            catch (Exception ex)
            {
                Log.LogWarning($"Could not bind to AzuExtendedPlayerInventory ({ex.Message}); the wings' trinket-slot compatibility is off.");
            }
        }

        private static int SlotIndex(string originalName)
        {
            if (_tryGetSlotIndexByName == null) return -1;

            try
            {
                object[] args = { originalName, -1, true };
                return (bool)_tryGetSlotIndexByName.Invoke(null, args) ? (int)args[1] : -1;
            }
            catch
            {
                return -1;
            }
        }

        private static int SlotIndexAt(Inventory inventory, Vector2i pos)
        {
            if (_tryGetSlotIndexAtGridPos == null || inventory == null) return -1;

            try
            {
                object[] args = { inventory, pos, -1 };
                return (bool)_tryGetSlotIndexAtGridPos.Invoke(null, args) ? (int)args[2] : -1;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>Wings are valid for AzuEPI's trinket cell whenever the rule lets them go there.</summary>
        private static void SlotValidatesPostfix(int slotIndex, ItemDrop.ItemData item, ref bool __result)
        {
            if (__result || slotIndex < 0 || !WingsItem.IsWings(item)) return;
            if (slotIndex != SlotIndex(TrinketSlotName)) return;

            __result = WingsSlot.MayUseTrinketSlot(item);
        }

        /// <summary>
        /// A drop onto one of AzuEPI's two cells is the player choosing that slot. Recorded before
        /// the move, because AzuEPI's auto-equip fires inside it.
        /// </summary>
        private static void DropItemPrefix(InventoryGrid __instance, ItemDrop.ItemData item, Vector2i pos, bool __runOriginal)
        {
            if (!__runOriginal || !WingsItem.IsWings(item) || Player.m_localPlayer == null) return;

            Inventory inventory = Player.m_localPlayer.GetInventory();
            if (inventory == null || __instance.GetInventory() != inventory) return;

            int index = SlotIndexAt(inventory, pos);
            if (index < 0) return;

            if (index == SlotIndex(TrinketSlotName)) WingsSlot.NoteDragTarget(item, WingsSlotChoice.Trinket);
            else if (index == SlotIndex(BackSlotName)) WingsSlot.NoteDragTarget(item, WingsSlotChoice.Back);
        }

        /// <summary>A drop that did not happen leaves no choice behind.</summary>
        private static void DropItemPostfix(ItemDrop.ItemData item, bool __result)
        {
            if (!__result && WingsItem.IsWings(item)) WingsSlot.ForgetDragTarget(item);
        }
    }
}
