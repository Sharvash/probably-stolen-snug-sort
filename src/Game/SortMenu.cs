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
        private static readonly FieldInfo HoverColorField = AccessTools.Field(typeof(ItemContextHandler), "textSelectColor");
        private static readonly FieldInfo SampleField = AccessTools.Field(typeof(ItemContextHandler), "buttonSortSmallEnd");
        private static readonly FieldInfo SpacingX = AccessTools.Field(typeof(GridPixelElement), "_xSpacing");
        private static readonly FieldInfo SpacingY = AccessTools.Field(typeof(GridPixelElement), "_ySpacing");
        private static readonly FieldInfo PadLeft = AccessTools.Field(typeof(RichTextElement), "leftPadding");
        private static readonly FieldInfo PadRight = AccessTools.Field(typeof(RichTextElement), "rightPadding");
        private static readonly FieldInfo PadTop = AccessTools.Field(typeof(RichTextElement), "topPadding");
        private static readonly FieldInfo PadBottom = AccessTools.Field(typeof(RichTextElement), "bottomPadding");

        /// <summary>Sets our rows apart from the game's blue ones.</summary>
        private const RenderHandler.ColorPalette RowColor = RenderHandler.ColorPalette.LightTurquoise;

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
            int rowWidth = sample.widthPixels;   // not the window's: that one includes its frame
            foreach (var row in rows) rowWidth = Math.Max(rowWidth, row.element.widthPixels);
            int width = window.widthPixels, height = window.heightPixels, rowHeight = Math.Max(1, sample.heightPixels);
            RichTextElement compact = Button(sample, rowWidth, rowHeight, ModEntry.Text("menu_compact"));
            RichTextElement byType = Button(sample, rowWidth, rowHeight, ModEntry.Text("menu_by_type"));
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
                window.ResizePixels(width + Math.Max(0, Math.Max(compact.widthPixels, byType.widthPixels) - rowWidth), height + 2 * (rowHeight + Math.Max(0, gapY)));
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

        private static void Need(bool done) { if (!done) throw new InvalidOperationException("The sort menu is built differently now."); }

        private static RichTextElement Button(RichTextElement sample, int width, int height, string text)
        {
            var button = new RichTextElement(false, width, height, true);
            button.SetPadding((int)PadLeft.GetValue(sample)!, (int)PadRight.GetValue(sample)!, (int)PadTop.GetValue(sample)!, (int)PadBottom.GetValue(sample)!);
            button.SetText(text, Math.Max(sample.maxCharWidth, text.Length), RowColor);
            button.Validate();
            button.handler.gameObject.tag = "ContextMenuNode";   // how the game tells a click on the menu from one beside it
            return button;
        }

        /// <summary>The game colours the row under the mouse, but only its own rows. This does the same for ours.</summary>
        internal static void Paint(ItemContextHandler menu, RichTextElement? hovered)
        {
            PixelWindow? window = Window(menu);
            if (_broken || window == null || !IsOurs(window)) return;
            var hover = (RenderHandler.ColorPalette)HoverColorField.GetValue(menu)!;
            PaintRow(_compact!, "menu_compact", hovered, hover);
            PaintRow(_byType!, "menu_by_type", hovered, hover);
        }

        private static void PaintRow(RichTextElement row, string key, RichTextElement? hovered, RenderHandler.ColorPalette hover)
        {
            string text = ModEntry.Text(key);
            row.SetText(text, Math.Max(row.maxCharWidth, text.Length), ReferenceEquals(row, hovered) ? hover : RowColor);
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

    [HarmonyPatch(typeof(ItemContextHandler), "UpdateSelectButtonColor")]
    internal static class HoverPatch
    {
        private static bool _failed;

        internal static void Postfix(ItemContextHandler __instance, RichTextElement selectedButton)
        {
            if (_failed) return;
            try { SortMenu.Paint(__instance, selectedButton); }
            catch (Exception ex) { _failed = true; ModEntry.Log?.Error("The sort menu rows could not be coloured: " + ex); }   // runs every frame: say it once
        }
    }

    [HarmonyPatch(typeof(ItemContextHandler), "ResetButtonColor")]
    internal static class ResetColorPatch
    {
        internal static void Postfix(ItemContextHandler __instance) => HoverPatch.Postfix(__instance, null!);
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
