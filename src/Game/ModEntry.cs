using SnugSort.Core;

namespace SnugSort
{
    public sealed class ModEntry : IMod
    {
        public const string Id = "snug_sort";
        internal static ModLog? Log;
        internal static ConfigEntry<bool>? Rotate;
        internal static ConfigEntry<int>? BudgetMs;

        public void Init(ModManifest manifest)
        {
            Log = new ModLog(manifest);
            ModConfig config = ModHelper.GetConfig(manifest.ID);
            Rotate = config.Define("rotate", true, "Snug Sort", () => Text("cfg_rotate"), tooltip: () => Text("cfg_rotate_tip"));
            BudgetMs = config.Define("budget_ms", 1000, "Snug Sort", () => Text("cfg_budget"), min: 200, max: 3000, tooltip: () => Text("cfg_budget_tip"));
        }

        public void OnEnable() { }
        public void OnDisable() => SortMenu.Forget();

        internal static string Text(string key) => ModHelper.GetLocalized(Id, key);
    }
}
