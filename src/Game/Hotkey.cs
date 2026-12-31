using System;
using SnugSort.Core;
using UnityEngine;

namespace SnugSort
{
    /// <summary>One key that sorts the container under the mouse. The player picks it in the game's own key bind options.</summary>
    internal static class Hotkey
    {
        private const string Saved = "snug_sort.key";
        private static KeyCode _key = KeyCode.None;
        private static bool _failed;

        internal static void Register()
        {
            _key = (KeyCode)PlayerPrefs.GetInt(Saved, (int)KeyCode.None);
            GameOptionRegistry.EnsureVanilla();   // otherwise our row would come before the game's own sections
            ModHelper.AddGameOptionKeyBind(ModEntry.Id, ModHelper.OPTION_SECTION_KEYBIND, "sort",
                () => ModEntry.Text("key_sort"), () => _key, Bind, () => ModEntry.Text("key_sort_tip"));
        }

        internal static void Unregister() => ModHelper.RemoveGameOptions(ModEntry.Id);

        private static void Bind(KeyCode key)
        {
            _key = key;
            PlayerPrefs.SetInt(Saved, (int)key);
            PlayerPrefs.Save();
        }

        /// <summary>Runs every frame, so it looks at the key before anything else.</summary>
        internal static void Tick()
        {
            if (_key == KeyCode.None || !Input.GetKeyDown(_key)) return;
            try
            {
                if (Sorter.Busy || !MayAct()) return;
                GameGridInventory? inventory = UnderMouse();
                if (inventory == null) Toast.Show("msg_no_container");
                else Sorter.Run(inventory, ModEntry.KeyMode);
            }
            catch (Exception ex)
            {
                if (!_failed) ModEntry.Log?.Error("The sort key failed: " + ex);
                _failed = true;
            }
        }

        /// <summary>Quiet wherever the game's own right click on a container would be, and while the player types or picks a key.</summary>
        private static bool MayAct()
        {
            StoreUIManager ui = StoreUIManager.Instance;
            if (ui == null || KeyBindHelper.SuppressHotkeys || StoreUIManager.IsAnyTyping() || ui.hoveringStoreUI) return false;
            if (ui.escapeUIManager != null && ui.escapeUIManager.menuPanel != null && ui.escapeUIManager.menuPanel.activeInHierarchy) return false;
            if (ui.gameOptionUIManager != null && ui.gameOptionUIManager.IsOpen) return false;
            ItemSelectHandler tool = ItemSelectHandler.current;
            if (tool != null && tool.IsEquipped) return false;
            ItemContextHandler menu = ItemContextHandler.current;
            return menu != null && menu.enabled && !ItemPinHelper.BlocksClicks && !Dragging();
        }

        internal static bool Dragging()
        {
            ItemMouseDragHandler one = ItemMouseDragHandler.current;
            ItemMultiSelectHandler many = ItemMultiSelectHandler.current;
            return one != null && one.IsDraggingItem || many != null && many.IsGroupDragging;
        }

        /// <summary>Over an item this is the container the item lies in, not the one it may be itself.</summary>
        private static GameGridInventory? UnderMouse()
        {
            GameItem item = RenderHandler.RaycastElement<GameItem>(Input.mousePosition);
            if (item != null) return item.parentInventory as GameGridInventory;
            return RenderHandler.RaycastFindParentElement<GameInventory>(Input.mousePosition) as GameGridInventory;
        }
    }

    /// <summary>The game calls mods on events only; the key needs a look every frame.</summary>
    public sealed class SnugSortRunner : MonoBehaviour
    {
        private void Update() => Hotkey.Tick();
    }
}
