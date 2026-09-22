using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WingsoftheValkyrie
{
    /// <summary>Which of the two equipment slots the wings may occupy. The server's rule.</summary>
    public enum WingsSlotPolicy
    {
        /// <summary>The back, unless a cape is already worn there and the trinket slot is free.</summary>
        Auto,

        /// <summary>Each player decides: PreferredWingsSlot, the AlternateSlotKey, or 'wov slot'.</summary>
        Either,

        TrinketOnly,
        BackOnly,
    }

    /// <summary>One concrete slot.</summary>
    public enum WingsSlotChoice
    {
        Back,
        Trinket,
    }

    /// <summary>
    /// Puts the wings on the back or in the trinket slot, as the server's WingsSlot rule and the
    /// player's own preference decide.
    ///
    /// The wings are, and stay, ItemType.Shoulder: the type is what the tooltip keys its armour
    /// line on, what every hash-based lookup in this mod assumes, and what a save records. Vanilla
    /// routes an item to a slot by that type alone -- Humanoid.EquipItem is one long type switch --
    /// so to reach the trinket slot the type is flipped to Trinket for the duration of that one
    /// call and put back in a finalizer, which is the same trick AzuExtendedPlayerInventory plays
    /// for the items it manages. Everything that reads the slot afterwards (the time-based
    /// durability drain, weight, status effects, IsItemEquiped, UnequipItem, the model) goes by
    /// the Humanoid field the item sits in, not by its type, so nothing else notices.
    ///
    /// Four vanilla readers do skip the trinket slot: body armour, damage resistances, eitr
    /// regeneration and combat wear (Player.GetBodyArmor, ApplyArmorDamageMods,
    /// GetEquipmentEitrRegenModifier, DamageArmorDurability -- the stamina modifiers already count
    /// it). Wings moved there would lose their armour and never wear out, so four patches put
    /// each back. Same wings, same stats, either slot; the one thing the trinket slot changes is
    /// that a real cape can be worn alongside.
    /// </summary>
    [HarmonyPatch]
    public static class WingsSlot
    {
        // Where the wings were last worn, kept on the item itself. m_customData is saved with the
        // inventory, copied by ItemData.Clone (so it survives a drop and a tombstone) and read
        // back on load -- which is exactly when it is needed. The login restore equips items in
        // inventory order, and without this a pair worn as a trinket would land on the back
        // before the cape came through and threw it off again.
        private const string SlotKey = "wotv.slot";
        private const string TrinketValue = "trinket";
        private const string BackValue = "back";

        // Choices made by clicking, held until the equip each belongs to arrives. The click queues
        // an "equipping" animation (m_equipDuration, a second for a cape chassis) and EquipItem
        // only runs when it ends -- by which time the modifier key has long been released. So the
        // key is read at the click and the answer handed forward, per item, because several
        // equips can be queued at once.
        private static readonly Dictionary<ItemDrop.ItemData, WingsSlotChoice> Pending =
            new Dictionary<ItemDrop.ItemData, WingsSlotChoice>();

        // Raised when the rule changes under a pair of wings, and lowered once they are where
        // the rule wants them. The move waits for the player to be on the ground, because an
        // unequip in mid-air is a fall; a move the game refuses is retried a few times and then
        // given up on, with a line in the log.
        private static bool _reseatWanted;
        private static float _reseatRetryAt;
        private static int _reseatAttempts;
        private const int ReseatMaxAttempts = 5;
        private const float ReseatRetrySeconds = 2f;

        private static bool _moving;
        private static bool _warnedNoTrinketSlot;

        // The armour pieces vanilla's combat wear draws from. Read only to count them.
        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> ChestItemRef =
            ReflectionUtil.TryFieldRef<Humanoid, ItemDrop.ItemData>("m_chestItem");
        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> LegItemRef =
            ReflectionUtil.TryFieldRef<Humanoid, ItemDrop.ItemData>("m_legItem");
        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> HelmetItemRef =
            ReflectionUtil.TryFieldRef<Humanoid, ItemDrop.ItemData>("m_helmetItem");

        // The item an upgrade is being applied to, so its slot memory can be carried onto the
        // upgraded item that replaces it.
        private static readonly AccessTools.FieldRef<InventoryGui, ItemDrop.ItemData> CraftUpgradeItemRef =
            ReflectionUtil.TryFieldRef<InventoryGui, ItemDrop.ItemData>("m_craftUpgradeItem");

        public static void Init()
        {
            if (ModConfig.File != null) ModConfig.File.SettingChanged += OnSettingChanged;
        }

        // ---- deciding --------------------------------------------------------------------------

        /// <summary>
        /// The slot a pair of wings goes to. A player-initiated equip (a click) is where the
        /// preference and the alternate key count; anything else -- the login restore, a drag
        /// within the inventory, another mod -- puts the wings back where they were last worn.
        /// </summary>
        internal static WingsSlotChoice Choose(Player player, ItemDrop.ItemData wings, bool playerInitiated)
        {
            if (!TrinketSlotUsable(wings)) return WingsSlotChoice.Back;

            switch (ModConfig.SlotPolicy.Value)
            {
                case WingsSlotPolicy.BackOnly:
                    return WingsSlotChoice.Back;

                case WingsSlotPolicy.TrinketOnly:
                    return WingsSlotChoice.Trinket;

                case WingsSlotPolicy.Either:
                {
                    if (playerInitiated)
                    {
                        WingsSlotChoice preferred = ModConfig.PreferredWingsSlot.Value;
                        return AlternateKeyHeld() ? Other(preferred) : preferred;
                    }

                    return TryRemembered(wings, out WingsSlotChoice remembered)
                        ? remembered
                        : ModConfig.PreferredWingsSlot.Value;
                }

                default: // Auto
                {
                    if (!playerInitiated && TryRemembered(wings, out WingsSlotChoice remembered)) return remembered;

                    ItemDrop.ItemData onBack = WingsItem.GetShoulderItem(player);
                    ItemDrop.ItemData asTrinket = WingsItem.GetTrinketItem(player);

                    // Swapping one pair for another keeps the slot.
                    if (WingsItem.IsWings(onBack)) return WingsSlotChoice.Back;
                    if (WingsItem.IsWings(asTrinket)) return WingsSlotChoice.Trinket;

                    // The back is home. A cape already there is left alone if the trinket slot
                    // can take the wings instead; a trinket already worn is never displaced,
                    // so with both slots taken the cape gives way, as it always did.
                    if (onBack == null) return WingsSlotChoice.Back;
                    if (asTrinket == null) return WingsSlotChoice.Trinket;
                    return WingsSlotChoice.Back;
                }
            }
        }

        private static bool TrinketSlotUsable(ItemDrop.ItemData wings)
        {
            if (!WingsItem.TrinketSlotAvailable)
            {
                if (!_warnedNoTrinketSlot)
                {
                    _warnedNoTrinketSlot = true;
                    Log.LogWarning("This game build has no trinket slot the mod can find, so the wings stay on the back whatever WingsSlot says.");
                }
                return false;
            }

            // Vanilla refuses to equip a trinket or utility item made on a lower world level (New
            // Game+), and that check runs inside EquipItem while the type reads Trinket. Wings it
            // would refuse go on the back instead: unwearable wings would be the worse outcome.
            return !MadeOnLowerWorldLevel(wings);
        }

        private static bool MadeOnLowerWorldLevel(ItemDrop.ItemData wings)
        {
            return Game.m_worldLevel > 0 && wings != null && wings.m_worldLevel < Game.m_worldLevel;
        }

        /// <summary>Whether the rule and the game would let this pair into the trinket slot at all.</summary>
        internal static bool MayUseTrinketSlot(ItemDrop.ItemData wings)
        {
            return ModConfig.SlotPolicy.Value != WingsSlotPolicy.BackOnly && TrinketSlotUsable(wings);
        }

        /// <summary>
        /// A drag onto a slot cell in an inventory mod is the player choosing that slot. It is
        /// recorded like a click, and held to the rule the same way: a slot the rule forbids is
        /// not a choice the player can make by dragging either.
        /// </summary>
        internal static void NoteDragTarget(ItemDrop.ItemData wings, WingsSlotChoice target)
        {
            if (wings == null) return;

            switch (ModConfig.SlotPolicy.Value)
            {
                case WingsSlotPolicy.BackOnly: target = WingsSlotChoice.Back; break;
                case WingsSlotPolicy.TrinketOnly: target = WingsSlotChoice.Trinket; break;
            }
            if (!TrinketSlotUsable(wings)) target = WingsSlotChoice.Back;

            Pending[wings] = target;
        }

        internal static void ForgetDragTarget(ItemDrop.ItemData wings)
        {
            if (wings != null) Pending.Remove(wings);
        }

        private static bool AlternateKeyHeld()
        {
            KeyboardShortcut key = ModConfig.AlternateSlotKey.Value;
            return key.MainKey != KeyCode.None && key.IsPressed();
        }

        // ---- equipping -------------------------------------------------------------------------

        /// <summary>
        /// The click. ToggleEquipped queues the equip rather than performing it, so this is the
        /// only moment the modifier key can be read against the player's intent. A second click
        /// on an item whose equip is still queued is vanilla's cancel, and drops the choice too.
        /// </summary>
        [HarmonyPatch(typeof(Player), "ToggleEquipped")]
        [HarmonyPrefix]
        private static void ToggleEquippedPrefix(Player __instance, ItemDrop.ItemData item)
        {
            if (!WingsItem.IsWings(item) || __instance.IsItemEquiped(item)) return;

            if (__instance.InAttack()) return;                       // vanilla ignores the click
            if (__instance.IsEquipActionQueued(item))                 // vanilla cancels the queued equip
            {
                Pending.Remove(item);
                return;
            }

            Pending[item] = Choose(__instance, item, playerInitiated: true);
        }

        [HarmonyPatch(typeof(Player), "RemoveEquipAction")]
        [HarmonyPostfix]
        private static void RemoveEquipActionPostfix(ItemDrop.ItemData item)
        {
            if (item != null) Pending.Remove(item);
        }

        [HarmonyPatch(typeof(Player), "ClearActionQueue")]
        [HarmonyPostfix]
        private static void ClearActionQueuePostfix()
        {
            Pending.Clear();
        }

        /// <summary>
        /// Flips the type to Trinket for the length of the call when that is where the wings are
        /// going. Vanilla's own early-outs (in an attack, swimming, broken, already equipped) are
        /// left to vanilla: nothing here changes state, and the finalizer restores the type
        /// whichever way the call ends.
        /// </summary>
        [HarmonyPatch(typeof(Humanoid), "EquipItem")]
        [HarmonyPrefix]
        private static void EquipItemPrefix(Humanoid __instance, ItemDrop.ItemData item, out ItemDrop.ItemData.ItemType? __state)
        {
            __state = null;
            if (!(__instance is Player player) || !WingsItem.IsWings(item) || player.IsItemEquiped(item)) return;

            WingsSlotChoice slot;
            if (Pending.TryGetValue(item, out slot))
            {
                Pending.Remove(item);
            }
            else
            {
                slot = Choose(player, item, playerInitiated: false);
            }

            if (slot != WingsSlotChoice.Trinket) return;

            __state = item.m_shared.m_itemType;
            item.m_shared.m_itemType = ItemDrop.ItemData.ItemType.Trinket;
        }

        /// <summary>
        /// After a successful equip: one pair at a time, so wings in the other slot come off; the
        /// slot is written onto the item; and the player is told where the wings went when the
        /// rule left it open.
        /// </summary>
        [HarmonyPatch(typeof(Humanoid), "EquipItem")]
        [HarmonyPostfix]
        private static void EquipItemPostfix(Humanoid __instance, ItemDrop.ItemData item, bool triggerEquipEffects, bool __result)
        {
            if (!__result || !(__instance is Player player) || !WingsItem.IsWings(item)) return;

            bool asTrinket = WingsItem.GetTrinketItem(player) == item;

            ItemDrop.ItemData other = asTrinket ? WingsItem.GetShoulderItem(player) : WingsItem.GetTrinketItem(player);
            if (other != null && other != item && WingsItem.IsWings(other)) player.UnequipItem(other, triggerEquipEffects);

            Remember(item, asTrinket ? WingsSlotChoice.Trinket : WingsSlotChoice.Back);

            WingsSlotPolicy policy = ModConfig.SlotPolicy.Value;
            if (triggerEquipEffects && player == Player.m_localPlayer
                && (policy == WingsSlotPolicy.Auto || policy == WingsSlotPolicy.Either))
            {
                player.Message(MessageHud.MessageType.TopLeft, asTrinket ? "Wings in your trinket slot." : "Wings on your back.");
            }
        }

        [HarmonyPatch(typeof(Humanoid), "EquipItem")]
        [HarmonyFinalizer]
        private static void EquipItemFinalizer(ItemDrop.ItemData item, ItemDrop.ItemData.ItemType? __state)
        {
            if (__state.HasValue && item != null && item.m_shared != null) item.m_shared.m_itemType = __state.Value;
        }

        // ---- the stats vanilla does not read off the trinket slot ------------------------------

        /// <summary>
        /// Vanilla sums the four armour pieces and THEN lets status effects modify the total
        /// (SEMan.ApplyArmorMods: an addition, then a multiplier). Adding the wings after that
        /// would leave them outside any multiplier, so their contribution is pushed through the
        /// same modifiers first: f(wings) - f(0) is exactly what the wings would have added had
        /// they been in the sum.
        /// </summary>
        [HarmonyPatch(typeof(Player), "GetBodyArmor")]
        [HarmonyPostfix]
        private static void GetBodyArmorPostfix(Player __instance, ref float __result)
        {
            ItemDrop.ItemData wings = TrinketWings(__instance);
            if (wings == null) return;

            float withWings = wings.GetArmor();
            float without = 0f;

            SEMan seman = __instance.GetSEMan();
            if (seman != null)
            {
                seman.ApplyArmorMods(ref withWings);
                seman.ApplyArmorMods(ref without);
            }

            __result += withWings - without;
        }

        [HarmonyPatch(typeof(Player), "ApplyArmorDamageMods")]
        [HarmonyPostfix]
        private static void ApplyArmorDamageModsPostfix(Player __instance, ref HitData.DamageModifiers mods)
        {
            ItemDrop.ItemData wings = TrinketWings(__instance);
            if (wings != null) mods.Apply(wings.m_shared.m_damageModifiers);
        }

        [HarmonyPatch(typeof(Player), "GetEquipmentEitrRegenModifier")]
        [HarmonyPostfix]
        private static void GetEquipmentEitrRegenModifierPostfix(Player __instance, ref float __result)
        {
            ItemDrop.ItemData wings = TrinketWings(__instance);
            if (wings != null) __result += wings.m_shared.m_eitrRegenModifier;
        }

        /// <summary>
        /// Combat wear. Vanilla picks one of the worn armour pieces (chest, legs, helmet, back)
        /// at random and charges it the hit; the trinket slot is not in the draw, so wings worn
        /// there would never break and the other three pieces would wear faster. Rather than
        /// rebuild vanilla's list, the draw is widened by one: with n vanilla candidates the
        /// wings take the hit with probability 1/(n+1), otherwise vanilla picks among its n as
        /// before -- which is exactly a uniform pick over n+1.
        /// </summary>
        [HarmonyPatch(typeof(Player), "DamageArmorDurability")]
        [HarmonyPrefix]
        private static bool DamageArmorDurabilityPrefix(Player __instance, HitData hit)
        {
            ItemDrop.ItemData wings = TrinketWings(__instance);
            if (wings == null || hit == null) return true;

            // Without every candidate field the draw cannot be widened fairly; vanilla stands.
            if (ChestItemRef == null || LegItemRef == null || HelmetItemRef == null) return true;

            float damage = hit.GetTotalPhysicalDamage() + hit.GetTotalElementalDamage();
            if (damage <= 0f) return true;

            int candidates = 0;
            if (ChestItemRef(__instance) != null) candidates++;
            if (LegItemRef(__instance) != null) candidates++;
            if (HelmetItemRef(__instance) != null) candidates++;
            if (WingsItem.GetShoulderItem(__instance) != null) candidates++;

            if (Random.Range(0, candidates + 1) != candidates) return true;

            wings.m_durability = Mathf.Max(0f, wings.m_durability - damage);
            return false;
        }

        /// <summary>
        /// The "+N armour" hint on the tooltip. Vanilla keys it on the item's type, so for wings
        /// it compares against whatever cape is on the back -- wrong both when the wings are the
        /// trinket already and when that is where they are about to go. Base armour (m_armor)
        /// rather than GetArmor(), to match the arithmetic of vanilla's four cases.
        /// </summary>
        [HarmonyPatch(typeof(Player), "TryGetArmorDifference")]
        [HarmonyPrefix]
        private static bool TryGetArmorDifferencePrefix(Player __instance, ItemDrop.ItemData item, ref float difference, ref bool __result)
        {
            if (!WingsItem.IsWings(item)) return true;

            ItemDrop.ItemData asTrinket = WingsItem.GetTrinketItem(__instance);
            if (asTrinket == item)
            {
                difference = -item.m_shared.m_armor;
                __result = true;
                return false;
            }

            // On the back already, or headed there: vanilla's Shoulder case is the right answer.
            // The prediction asks the same question a click would, alternate key included.
            if (__instance.IsItemEquiped(item)) return true;
            if (Choose(__instance, item, playerInitiated: true) != WingsSlotChoice.Trinket) return true;

            difference = item.m_shared.m_armor - (WingsItem.IsWings(asTrinket) ? asTrinket.m_shared.m_armor : 0f);
            __result = true;
            return false;
        }

        // ---- upgrading -------------------------------------------------------------------------

        /// <summary>
        /// An upgrade at the bench is a new item: vanilla removes the old one and adds a fresh one
        /// at the same grid position through an AddItem overload that carries no custom data, so
        /// the slot memory would be lost. It is carried across here.
        /// </summary>
        [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
        [HarmonyPrefix]
        private static void DoCraftingPrefix(InventoryGui __instance, out UpgradeMemory __state)
        {
            __state = null;
            if (CraftUpgradeItemRef == null) return;

            ItemDrop.ItemData old = CraftUpgradeItemRef(__instance);
            if (!WingsItem.IsWings(old) || !TryRemembered(old, out WingsSlotChoice slot)) return;

            __state = new UpgradeMemory { PrefabName = old.m_dropPrefab.name, GridPos = old.m_gridPos, Slot = slot };
        }

        [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
        [HarmonyPostfix]
        private static void DoCraftingPostfix(Player player, UpgradeMemory __state)
        {
            if (__state == null || player == null) return;

            ItemDrop.ItemData fresh = player.GetInventory()?.GetItemAt(__state.GridPos.x, __state.GridPos.y);
            if (!WingsItem.IsWings(fresh) || fresh.m_dropPrefab.name != __state.PrefabName) return;
            if (TryRemembered(fresh, out _)) return; // already carries one of its own

            Remember(fresh, __state.Slot);
        }

        private sealed class UpgradeMemory
        {
            public string PrefabName;
            public Vector2i GridPos;
            public WingsSlotChoice Slot;
        }

        // ---- moving worn wings -----------------------------------------------------------------

        private static void OnSettingChanged(object sender, SettingChangedEventArgs args)
        {
            if (ModConfig.SlotPolicy == null || args == null || args.ChangedSetting != ModConfig.SlotPolicy.SourceConfig) return;

            _reseatWanted = true;
            _reseatAttempts = 0;
            _reseatRetryAt = 0f;
        }

        /// <summary>
        /// Once per frame for the local player. Moves worn wings out of a slot the rule no longer
        /// allows, as soon as it is safe to take them off.
        /// </summary>
        internal static void Tick(Player player)
        {
            if (!_reseatWanted || player == null || player != Player.m_localPlayer) return;

            ItemDrop.ItemData wings = WingsItem.GetEquippedWings(player);
            if (wings == null)
            {
                _reseatWanted = false;
                return;
            }

            WingsSlotChoice current = WingsItem.GetTrinketItem(player) == wings ? WingsSlotChoice.Trinket : WingsSlotChoice.Back;
            WingsSlotChoice wanted = current;

            switch (ModConfig.SlotPolicy.Value)
            {
                case WingsSlotPolicy.TrinketOnly: wanted = WingsSlotChoice.Trinket; break;
                case WingsSlotPolicy.BackOnly: wanted = WingsSlotChoice.Back; break;
            }
            if (!TrinketSlotUsable(wings)) wanted = WingsSlotChoice.Back;

            if (wanted == current)
            {
                _reseatWanted = false;
                return;
            }

            if (!SafeToMove(player) || Time.time < _reseatRetryAt) return; // next frame

            if (Move(player, wings, wanted))
            {
                _reseatWanted = false;
                player.Message(MessageHud.MessageType.TopLeft,
                    wanted == WingsSlotChoice.Trinket ? "The server moved your wings to the trinket slot." : "The server moved your wings to your back.");
                return;
            }

            _reseatAttempts++;
            _reseatRetryAt = Time.time + ReseatRetrySeconds;
            if (_reseatAttempts >= ReseatMaxAttempts)
            {
                _reseatWanted = false;
                Log.LogWarning($"The wings could not be moved to the slot WingsSlot now requires after {ReseatMaxAttempts} attempts; they stay where they are until re-equipped.");
            }
        }

        private static bool SafeToMove(Player player)
        {
            return player.IsOnGround() && !player.IsSwimming() && !player.InWater()
                   && !player.InAttack() && !player.InDodge() && !player.IsDead() && !player.IsTeleporting();
        }

        /// <summary>
        /// Takes worn wings off and puts them straight back on in <paramref name="slot"/>. If the
        /// game refuses the second half, they go back where they were: the one outcome not
        /// allowed is a player left standing without the wings they were wearing.
        /// </summary>
        private static bool Move(Player player, ItemDrop.ItemData wings, WingsSlotChoice slot)
        {
            if (_moving || player == null || wings == null) return false;

            WingsSlotChoice previous = WingsItem.GetTrinketItem(player) == wings ? WingsSlotChoice.Trinket : WingsSlotChoice.Back;

            _moving = true;
            try
            {
                player.UnequipItem(wings, triggerEquipEffects: false);

                Pending[wings] = slot;
                if (player.EquipItem(wings, triggerEquipEffects: false)) return true;

                Pending[wings] = previous;
                if (!player.EquipItem(wings, triggerEquipEffects: false))
                {
                    Log.LogWarning("The wings could not be re-equipped after a slot change; they are in the inventory.");
                }
                return false;
            }
            finally
            {
                Pending.Remove(wings);
                _moving = false;
            }
        }

        // ---- console ---------------------------------------------------------------------------

        /// <summary>
        /// 'wov slot': no argument reports; 'back' or 'trinket' sets the preference and, where the
        /// rule leaves the choice to the player, moves worn wings there on the spot.
        /// </summary>
        internal static IEnumerable<string> Command(Player player, string argument)
        {
            WingsSlotPolicy policy = ModConfig.SlotPolicy.Value;
            ItemDrop.ItemData wings = WingsItem.GetEquippedWings(player);
            string worn = wings == null
                ? "You are not wearing wings."
                : "Your wings are " + Describe(WingsItem.GetTrinketItem(player) == wings ? WingsSlotChoice.Trinket : WingsSlotChoice.Back) + ".";

            if (string.IsNullOrEmpty(argument))
            {
                yield return "Server rule (WingsSlot): " + policy + ". " + DescribePolicy(policy);
                yield return "Your preference (PreferredWingsSlot): " + Describe(ModConfig.PreferredWingsSlot.Value) + ". Alternate key: " + ModConfig.AlternateSlotKey.Value + ".";
                yield return worn;
                yield break;
            }

            WingsSlotChoice choice;
            switch (argument)
            {
                case "back": choice = WingsSlotChoice.Back; break;
                case "trinket": choice = WingsSlotChoice.Trinket; break;
                default:
                    yield return "Say 'wov slot back' or 'wov slot trinket'.";
                    yield break;
            }

            ModConfig.PreferredWingsSlot.Value = choice;
            yield return "Preferred wing slot set to " + Describe(choice) + ".";

            if (policy != WingsSlotPolicy.Either)
            {
                yield return "The server's rule is " + policy + ", so the preference waits until an admin sets WingsSlot to Either.";
                yield break;
            }

            if (wings == null)
            {
                yield return "The next pair you equip goes there.";
                yield break;
            }

            if ((WingsItem.GetTrinketItem(player) == wings) == (choice == WingsSlotChoice.Trinket))
            {
                yield return worn;
                yield break;
            }

            if (choice == WingsSlotChoice.Trinket && !TrinketSlotUsable(wings))
            {
                yield return MadeOnLowerWorldLevel(wings)
                    ? "These wings were made on a lower world level, and the game will not take them as a trinket here. They stay on your back."
                    : "This game build has no trinket slot the mod can find. They stay on your back.";
                yield break;
            }

            if (!SafeToMove(player))
            {
                yield return "Land first - wings are not moved in mid-air. Re-equip them once you are down, or run this again.";
                yield break;
            }

            yield return Move(player, wings, choice)
                ? "Wings moved " + Describe(choice) + "."
                : "The wings could not be moved right now and stay where they were.";
        }

        // ---- helpers ---------------------------------------------------------------------------

        private static ItemDrop.ItemData TrinketWings(Player player)
        {
            ItemDrop.ItemData item = WingsItem.GetTrinketItem(player);
            return WingsItem.IsWings(item) ? item : null;
        }

        private static bool TryRemembered(ItemDrop.ItemData wings, out WingsSlotChoice slot)
        {
            slot = WingsSlotChoice.Back;
            if (wings == null || wings.m_customData == null || !wings.m_customData.TryGetValue(SlotKey, out string stored)) return false;

            if (stored == TrinketValue)
            {
                slot = WingsSlotChoice.Trinket;
                return true;
            }
            return stored == BackValue;
        }

        private static void Remember(ItemDrop.ItemData wings, WingsSlotChoice slot)
        {
            if (wings == null) return;
            if (wings.m_customData == null) wings.m_customData = new Dictionary<string, string>();
            wings.m_customData[SlotKey] = slot == WingsSlotChoice.Trinket ? TrinketValue : BackValue;
        }

        private static WingsSlotChoice Other(WingsSlotChoice slot) =>
            slot == WingsSlotChoice.Trinket ? WingsSlotChoice.Back : WingsSlotChoice.Trinket;

        private static string Describe(WingsSlotChoice slot) =>
            slot == WingsSlotChoice.Trinket ? "in the trinket slot" : "on your back";

        private static string DescribePolicy(WingsSlotPolicy policy)
        {
            switch (policy)
            {
                case WingsSlotPolicy.Either: return "You choose - set a preference here, or hold the alternate key while equipping.";
                case WingsSlotPolicy.TrinketOnly: return "Wings always go in the trinket slot.";
                case WingsSlotPolicy.BackOnly: return "Wings always go on your back.";
                default: return "Wings go on your back unless a cape is already there and the trinket slot is free.";
            }
        }
    }
}
