using System;

namespace SnugSort.Core
{
    /// <summary>An item has several types in the game (WEAPON and FIREARM, for example); this picks the one to group by.</summary>
    public static class ItemKinds
    {
        // The first match wins.
        private static readonly string[] Order =
        {
            "STORAGE", "SUPPLY_CRATE", "MODULE", "MACHINE", "ENERGY_CELL", "ACCESS_CARD", "WEAPON", "AMMUNITION", "MUNITION", "ARMOR",
            "NARCOTIC", "MEDICAL", "SEED", "FOOD", "BREVAGE", "ALCOHOL", "WATER_PURIFICATION_SUPPLY", "SUBSTANCE",
            "CHEMICAL_SUPPLIES", "TOOL", "MATERIAL", "DOCUMENT", "ART", "LUXURY_ITEM", "HOUSEHOLD_GOOD", "JUNK",
        };

        public static string Pick(string[] types, bool opens)
        {
            foreach (string kind in Order) if (Array.IndexOf(types, kind) >= 0) return kind;
            // Backpacks and satchels have no type at all, but they open like a container.
            return types.Length > 0 ? types[0] : opens ? "STORAGE" : "";
        }
    }
}
