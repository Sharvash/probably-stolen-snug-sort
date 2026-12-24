using System;

namespace SnugSort
{
    public sealed class ModEntry : IMod
    {
        public const string Id = "snug_sort";
        internal static ModLog? Log;
        internal static ConfigEntry<bool>? Rotate;
        internal static ConfigEntry<string>? Quality;

        // The game shows these as they are and saves the chosen one, so they are in both languages and must not change.
        internal static readonly string[] Qualities = { "Fast / Быстро", "Normal / Обычно", "Best / Качественно" };
        private static readonly int[] Budgets = { 300, 1000, 3000 };

        /// <summary>How long the packer may search, in milliseconds.</summary>
        internal static int BudgetMs
        {
            get
            {
                int i = Array.IndexOf(Qualities, Quality?.Value);
                return Budgets[i < 0 ? 1 : i];
            }
        }

        public void Init(ModManifest manifest)
        {
            Log = new ModLog(manifest);
            ModConfig config = ModHelper.GetConfig(manifest.ID);
            Rotate = config.Define("rotate", true, "Snug Sort", () => Text("cfg_rotate"), tooltip: () => Text("cfg_rotate_tip"));
            Quality = config.Define("quality", Qualities[1], "Snug Sort", () => Text("cfg_quality"), Qualities, () => Text("cfg_quality_tip"), false);
        }

        public void OnEnable() { }
        public void OnDisable() => SortMenu.Forget();

        internal static string Text(string key) => ModHelper.GetLocalized(Id, key);
    }
}
