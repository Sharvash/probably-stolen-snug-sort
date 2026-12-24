using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SnugSort.Core;

namespace SnugSort
{
    /// <summary>Two rows on top of the game's own sort menu. The game's rows stay as they are.</summary>
    internal static class SortMenu
    {
        private static readonly FieldInfo WindowField = AccessTools.Field(typeof(ItemContextHandler), "sortWindow");
        private static readonly FieldInfo InventoryField = AccessTools.Field(typeof(ItemContextHandler), "currentInventory");
        private static readonly FieldInfo ColorField = AccessTools.Field(typeof(ItemContextHandler), "textColor");
        private static readonly FieldInfo SampleField = AccessTools.Field(typeof(ItemContextHandler), "buttonSortSmallEnd");
        private static readonly FieldInfo SpacingX = AccessTools.Field(typeof(GridPixelElement), "_xSpacing");
        private static readonly FieldInfo SpacingY = AccessTools.Field(typeof(GridPixelElement), "_ySpacing");
        private static readonly FieldInfo PadLeft = AccessTools.Field(typeof(RichTextElement), "leftPadding");
        private static readonly FieldInfo PadRight = AccessTools.Field(typeof(RichTextElement), "rightPadding");
        private static readonly FieldInfo PadTop = AccessTools.Field(typeof(RichTextElement), "topPadding");
        private static readonly FieldInfo PadBottom = AccessTools.Field(typeof(RichTextElement), "bottomPadding");

        private static PixelWindow? _window;
        private static GridPixelElement? _grid;
        private static RichTextElement? _compact, _byType;
        private static bool _broken;

        internal static void Forget() { _window = null; _grid = null; _compact = _byType = null; }

        private static PixelWindow? Window(ItemContextHandler menu) => WindowField.GetValue(menu) as PixelWindow;
        private static bool IsOurs(PixelWindow window) => _grid != null && ReferenceEquals(window, _window) && ReferenceEquals(window.childElement, _grid);

        internal static void AddRows(ItemContextHandler menu)
        {
            if (_broken) return;
            PixelWindow? window = Window(menu);
            if (window == null || IsOurs(window)) return;
            if (!(window.childElement is GridPixelElement old) || !(SampleField.GetValue(menu) is RichTextElement sample)) return;

            var rows = new List<(PixelElement element, int x, int y)>();
            for (int y = 0; y < old.gridHeight; y++)
                for (int x = 0; x < old.gridWidth; x++)
                    if (old.GetElement(x, y) is PixelElement element) rows.Add((element, x, y));
            int width = window.widthPixels, height = window.heightPixels, rowHeight = Math.Max(1, sample.heightPixels);
            string? vanilla = VanillaRow();
            RichTextElement compact = Button(menu, sample, width, rowHeight, Label(vanilla, "menu_compact"));
            RichTextElement byType = Button(menu, sample, width, rowHeight, Label(vanilla, "menu_by_type"));
            int gapX = (int)SpacingX.GetValue(old)!, gapY = (int)SpacingY.GetValue(old)!;
            var grid = new GridPixelElement(old.gridWidth, old.gridHeight + 2, false).SetSpacing(gapX, gapY);
            grid.justifyWidth = old.justifyWidth;
            grid.searchUsingPriority = old.searchUsingPriority;
            try
            {
                Need(window.Detach(old));
                old.DetachAll();
                Need(grid.AttachPos(compact, 0, 0));
                Need(grid.AttachPos(byType, 0, 1));
                foreach (var (element, x, y) in rows) Need(grid.AttachPos(element, x, y + 2));
                Need(window.Attach(grid));
                window.ResizePixels(Math.Max(width, Math.Max(compact.widthPixels, byType.widthPixels)), height + 2 * (rowHeight + Math.Max(0, gapY)));
                window.Validate();
                _window = window; _grid = grid; _compact = compact; _byType = byType;
            }
            catch
            {
                _broken = true;   // the game's own menu comes back, and we leave it alone until the next start
                Forget();
                if (ReferenceEquals(window.childElement, grid)) window.Detach(grid);
                grid.DetachAll();
                old.DetachAll();
                foreach (var (element, x, y) in rows) old.AttachPos(element, x, y);
                if (window.childElement == null) window.Attach(old);
                window.ResizePixels(width, height);
                window.Validate();
                throw;
            }
        }

        /// <summary>The game's "to the top, largest first" in the player's language: our rows fill from the top as well.</summary>
        private static string? VanillaRow()
        {
            try { return LocHelper.GetLocalizedMechanic("handler_btn_sort_big"); }
            catch (Exception ex) { ModEntry.Log?.Warning("The game's sort menu text could not be read: " + ex.Message); return null; }
        }

        private static string Label(string? vanilla, string key)
        {
            string label = MenuLabel.Like(vanilla, ModEntry.Text(key));
            ModEntry.Log?.Log($"Menu row \"{label}\", worded after \"{vanilla}\".");
            return label;
        }

        private static void Need(bool done) { if (!done) throw new InvalidOperationException("The sort menu is built differently now."); }

        private static RichTextElement Button(ItemContextHandler menu, RichTextElement sample, int width, int height, string text)
        {
            var button = new RichTextElement(false, width, height, true);
            button.SetPadding((int)PadLeft.GetValue(sample)!, (int)PadRight.GetValue(sample)!, (int)PadTop.GetValue(sample)!, (int)PadBottom.GetValue(sample)!);
            button.SetText(text, Math.Max(sample.maxCharWidth, text.Length), (RenderHandler.ColorPalette)ColorField.GetValue(menu)!);
            button.Validate();
            button.handler.gameObject.tag = "ContextMenuNode";   // how the game tells a click on the menu from one beside it
            return button;
        }

        /// <summary>True when the click was on one of our rows.</summary>
        internal static bool Click(ItemContextHandler menu, RichTextElement button)
        {
            PixelWindow? window = Window(menu);
            if (button == null || window == null || !IsOurs(window)) return false;
            bool byType = ReferenceEquals(button, _byType);
            if (!byType && !ReferenceEquals(button, _compact)) return false;
            var inventory = InventoryField.GetValue(menu) as GameGridInventory;
            window.Hide();
            if (inventory != null) Sorter.Run(inventory, byType ? PackMode.ByType : PackMode.Compact);
            return true;
        }
    }

    [HarmonyPatch(typeof(ItemContextHandler), "OnEventInit")]
    internal static class OpenPatch
    {
        internal static void Postfix(ItemContextHandler __instance, bool __result)
        {
            if (!__result) return;
            try { SortMenu.AddRows(__instance); }
            catch (Exception ex) { ModEntry.Log?.Error("The sort menu rows could not be added: " + ex); }
        }
    }

    [HarmonyPatch(typeof(ItemContextHandler), "TriggerButton")]
    internal static class ClickPatch
    {
        internal static bool Prefix(ItemContextHandler __instance, RichTextElement button)
        {
            try { return !SortMenu.Click(__instance, button); }
            catch (Exception ex) { ModEntry.Log?.Error("The click on the sort menu failed: " + ex); return true; }
        }
    }
}
