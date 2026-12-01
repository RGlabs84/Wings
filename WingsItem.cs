using HarmonyLib;

namespace WingsoftheValkyrie
{
    /// <summary>
    /// Everything that identifies one tier of wings. The instances in
    /// <see cref="WingsItem.Tiers"/> are the single place a tier is described, so adding one
    /// means adding a row here and a config section, not editing five switch statements.
    /// </summary>
    public sealed class WingsTier
    {
        /// <summary>The prefab name. This is the item's identity everywhere that matters -- the
        /// ZDO prefab hash, the ObjectDB key and the string written into every inventory save --
        /// so it must never change once shipped.</summary>
        public readonly string PrefabName;

        /// <summary>The vanilla cape whose prefab supplies the chassis: ZNetView, Rigidbody,
        /// ZSyncTransform, ItemDrop and a dropped-item model. Its *stats* are not inherited;
        /// every field the wings care about is written explicitly in <see cref="WingsFactory"/>.</summary>
        public readonly string DonorPrefab;

        /// <summary>SharedData.m_name. Byte-identical to what the Jotunn build produced, so a
        /// character upgrading from 2.0.4 keeps their known-recipe entry.</summary>
        public readonly string DisplayName;

        public readonly string Description;
        public readonly string IconFile;

        public readonly int Hash;

        public WingsTier(string prefabName, string donorPrefab, string displayName, string description, string iconFile)
        {
            PrefabName = prefabName;
            DonorPrefab = donorPrefab;
            DisplayName = displayName;
            Description = description;
            IconFile = iconFile;
            Hash = prefabName.GetStableHashCode();
        }

        public ModConfig.TierConfig Config => ModConfig.GetTier(PrefabName);
    }

    public static class WingsItem
    {
        public const string TrainerName = "WingsOf_Trainer";
        public const string CrudeName = "WingsOf_Crude";
        public const string TrollName = "WingsOf_Troll";
        public const string LoxName = "WingsOf_Lox";
        public const string DragonName = "WingsOf_Dragon";

        public static readonly WingsTier[] Tiers =
        {
            new WingsTier(TrainerName, "CapeDeerHide", "Wings of the Valkyrie (Trainer)",
                "Practice wings. They teach the sky twice as fast, but fly low and tire you quickly.", "wings_trainer.png"),

            new WingsTier(CrudeName, "CapeDeerHide", "Wings of the Valkyrie (Crude)",
                "Rough but capable wings. Every beat takes real effort.", "wings_crude.png"),

            new WingsTier(TrollName, "CapeTrollHide", "Wings of the Valkyrie (Troll)",
                "Improved glide and lift.", "wings_troll.png"),

            new WingsTier(LoxName, "CapeLox", "Wings of the Valkyrie (Lox)",
                "High glide speed, strong lift.", "wings_lox.png"),

            new WingsTier(DragonName, "CapeFeather", "Wings of the Valkyrie (Dragon)",
                "Unlimited sky ceiling and excellent speed.", "wings_dragon.png"),
        };

        // VisEquipment only ever exposes the *hash* of an equipped item, so all remote-player
        // lookups have to match on hashes rather than prefab names.
        //
        // Valheim 1.0 turned the eleven m_*Item fields into int hashes and gave AttachArmor /
        // SetShoulderEquipped a trailing `quality` parameter, none of which this file reads. It
        // also added a trinket slot: Humanoid.m_trinketItem, VisEquipment.SetTrinketItem(string)
        // (string-keyed, unlike every other setter) and an int m_currentTrinketItemHash like the
        // rest. Since 2.2.0 the wings may be worn in that slot as well as on the back -- see
        // WingsSlot -- so every "what is this player wearing" question below asks both slots. The
        // item's type stays Shoulder throughout: the slot is where the wings are worn, not what
        // they are, and the type is what the tooltip and every hash lookup here key on.
        private static readonly int TrainerHash = TrainerName.GetStableHashCode();
        private static readonly int CrudeHash = CrudeName.GetStableHashCode();
        private static readonly int TrollHash = TrollName.GetStableHashCode();
        private static readonly int LoxHash = LoxName.GetStableHashCode();
        private static readonly int DragonHash = DragonName.GetStableHashCode();

        // Cached field refs: these run once per player per frame, so Traverse is too slow.
        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> ShoulderItemRef =
            ReflectionUtil.TryFieldRef<Humanoid, ItemDrop.ItemData>("m_shoulderItem");
        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> TrinketItemRef =
            ReflectionUtil.TryFieldRef<Humanoid, ItemDrop.ItemData>("m_trinketItem");
        private static readonly AccessTools.FieldRef<VisEquipment, int> CurrentShoulderHashRef =
            ReflectionUtil.TryFieldRef<VisEquipment, int>("m_currentShoulderItemHash");

        /// <summary>False on a game build without Humanoid.m_trinketItem. The wings then stay on
        /// the back whatever the config says, and WingsSlot says so once in the log.</summary>
        public static bool TrinketSlotAvailable => TrinketItemRef != null;

        public static void Init()
        {
            WingsFactory.Init();
        }

        /// <summary>Maps an item hash back to one of our wing prefab names, or null.</summary>
        public static string GetWingsNameFromHash(int hash)
        {
            if (hash == TrainerHash) return TrainerName;
            if (hash == CrudeHash) return CrudeName;
            if (hash == TrollHash) return TrollName;
            if (hash == LoxHash) return LoxName;
            if (hash == DragonHash) return DragonName;
            return null;
        }

        public static bool IsWingsHash(int hash)
        {
            return GetWingsNameFromHash(hash) != null;
        }

        /// <summary>Inverse of <see cref="GetWingsNameFromHash"/>. 0 for null or any other name.</summary>
        public static int GetHashFromWingsName(string wingsName)
        {
            switch (wingsName)
            {
                case TrainerName: return TrainerHash;
                case CrudeName: return CrudeHash;
                case TrollName: return TrollHash;
                case LoxName: return LoxHash;
                case DragonName: return DragonHash;
                default: return 0;
            }
        }

        /// <summary>True for any tier of wings, whatever slot it is in or whether it is worn.</summary>
        public static bool IsWings(ItemDrop.ItemData item)
        {
            return item != null && item.m_dropPrefab != null && IsWingsHash(item.m_dropPrefab.name.GetStableHashCode());
        }

        /// <summary>The item in the back (cape) slot, or null. Owner-only, like the field.</summary>
        internal static ItemDrop.ItemData GetShoulderItem(Humanoid humanoid)
        {
            return humanoid != null && ShoulderItemRef != null ? ShoulderItemRef(humanoid) : null;
        }

        /// <summary>The item in the trinket slot, or null. Owner-only, like the field.</summary>
        internal static ItemDrop.ItemData GetTrinketItem(Humanoid humanoid)
        {
            return humanoid != null && TrinketItemRef != null ? TrinketItemRef(humanoid) : null;
        }

        /// <summary>
        /// The wings a player is genuinely wearing, in either slot, or null. Authoritative, and so
        /// only meaningful for the local player: Humanoid.m_shoulderItem and m_trinketItem are
        /// owner-only and null for everyone else.
        ///
        /// It deliberately does NOT fall back to the model's hashes. **Appearance is not
        /// evidence.** AzuExtendedPlayerInventory's vanity slots prefix VisEquipment.SetShoulderEquipped
        /// (and SetTrinketEquipped) and overwrite the hash with whatever the player chose to *look*
        /// like, and that hash is what lands in m_current*ItemHash -- so up to 2.0.2 a Deer Cape
        /// transformed into wings granted real flight, wings the wearer did not have to own, craft
        /// or even carry.
        ///
        /// Reading only the equipped item settles both directions at once: a costume never flies,
        /// and real wings worn under a costume always do.
        /// </summary>
        public static ItemDrop.ItemData GetEquippedWings(Player player)
        {
            if (player == null) return null;

            ItemDrop.ItemData onBack = GetShoulderItem(player);
            if (IsWings(onBack)) return onBack;

            ItemDrop.ItemData asTrinket = GetTrinketItem(player);
            return IsWings(asTrinket) ? asTrinket : null;
        }

        public static string GetEquippedWingsName(Player player)
        {
            if (player == null) return null;

            // Missing field refs mean the game moved the equipment fields out from under us.
            // Fall back to the model rather than grounding every player at once: a stale
            // reflection handle must not cost people flight they crafted, and of the two ways to
            // be wrong, letting a costume fly is much the smaller.
            if (ShoulderItemRef == null && TrinketItemRef == null) return GetVisualWingsName(player);

            var wings = GetEquippedWings(player);
            return wings != null ? GetWingsNameFromHash(wings.m_dropPrefab.name.GetStableHashCode()) : null;
        }

        /// <summary>
        /// The upgrade level of the wings a player is wearing, or 1. Only the local player's
        /// quality is ever needed: it feeds the flight physics, which run on the owning client.
        /// It is deliberately not published on the ZDO -- remote clients draw the wings, they do
        /// not fly them.
        /// </summary>
        public static int GetEquippedWingsQuality(Player player)
        {
            var wings = GetEquippedWings(player);
            return wings != null ? wings.m_quality : 1;
        }

        /// <summary>
        /// What a player's model is wearing on its back, or null. **Cosmetic only.** This is the
        /// post-vanity hash, so it can name wings nobody equipped and stay silent about wings
        /// somebody did -- never gate flight on it. It is the last resort for drawing a remote
        /// player whose owner is on a build that does not publish its tier.
        ///
        /// Deliberately the back only. Every build old enough not to publish the tier predates
        /// the trinket slot, so reading the trinket hash here could never find real wings -- it
        /// could only be fooled by a trinket-slot costume.
        /// </summary>
        public static string GetVisualWingsName(Player player)
        {
            if (player == null || CurrentShoulderHashRef == null) return null;

            var visEq = player.GetComponent<VisEquipment>();
            return visEq != null ? GetWingsNameFromHash(CurrentShoulderHashRef(visEq)) : null;
        }

        public static bool IsWingsEquipped(Player player)
        {
            return GetEquippedWingsName(player) != null;
        }
    }
}
