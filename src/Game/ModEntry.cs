using System;
using SnugSort.Core;
using UnityEngine;

namespace SnugSort
{
    public sealed class ModEntry : IMod
    {
        public const string Id = "snug_sort";
        internal static ModLog? Log;
        internal static ConfigEntry<bool>? Rotate;
        internal static ConfigEntry<bool>? KeepMachines;
        internal static ConfigEntry<bool>? Messages;
        internal static ConfigEntry<string>? Quality;
        internal static ConfigEntry<string>? KeySort;
        private static GameObject? _runner;

        // The game shows these as they are and saves the chosen one, so they are in both languages and must not change.
        internal static readonly string[] Qualities = { "Fast / Быстро", "Normal / Обычно", "Best / Качественно" };
        internal static readonly string[] KeySorts = { "Compact / Плотно", "Compact by Type / Плотно по типам" };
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

        /// <summary>What the key does.</summary>
        internal static PackMode KeyMode => KeySort?.Value == KeySorts[1] ? PackMode.ByType : PackMode.Compact;

        public void Init(ModManifest manifest)
        {
            Log = new ModLog(manifest);
            ModConfig config = ModHelper.GetConfig(manifest.ID);
            Rotate = config.Define("rotate", true, "Snug Sort", () => Text("cfg_rotate"), tooltip: () => Text("cfg_rotate_tip"));
            Quality = config.Define("quality", Qualities[1], "Snug Sort", () => Text("cfg_quality"), Qualities, () => Text("cfg_quality_tip"), false);
            KeepMachines = config.Define("keep_machines", false, "Snug Sort", () => Text("cfg_keep_machines"), tooltip: () => Text("cfg_keep_machines_tip"));
            KeySort = config.Define("key_sort", KeySorts[0], "Snug Sort", () => Text("cfg_key_sort"), KeySorts, () => Text("cfg_key_sort_tip"), false);
            Messages = config.Define("messages", true, "Snug Sort", () => Text("cfg_messages"), tooltip: () => Text("cfg_messages_tip"));
        }

        public void OnEnable()
        {
            // Without these the menu rows still work, so a failure here must not take the mod down.
            try
            {
                if (_runner == null)
                {
                    _runner = new GameObject("SnugSort");
                    UnityEngine.Object.DontDestroyOnLoad(_runner);
                    Toast.Attach(_runner.AddComponent<ToastView>());
                    _runner.AddComponent<SnugSortRunner>();
                }
                Hotkey.Register();
            }
            catch (Exception ex) { Log?.Error("The sort key is not available: " + ex); }
        }

        public void OnDisable()
        {
            SortMenu.Forget();
            Toast.Detach();
            if (_runner != null) UnityEngine.Object.Destroy(_runner);
            _runner = null;
            try { Hotkey.Unregister(); }
            catch (Exception ex) { Log?.Warning("The sort key stays in the options: " + ex.Message); }
        }

        internal static string Text(string key) => ModHelper.GetLocalized(Id, key);
    }
}
