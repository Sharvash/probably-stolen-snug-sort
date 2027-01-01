using SnugSort;
using SnugSort.Core;

/// <summary>Runs the mod's game part against the stand-ins in GameStubs.cs.</summary>
static class GameTests
{
    static int _bad;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what); if (!ok) _bad++; }

    static GridShape Shape(string s, int x, int y, int pad = 0)
    {
        var g = s.Split('/'); var r = new GridShape { minX = x, minY = y, w = g[0].Length, h = g.Length, pad = pad };
        for (int yy = 0; yy < g.Length; yy++) for (int xx = 0; xx < g[0].Length; xx++) if (g[yy][xx] == '#') r.cells.Add((xx, yy));
        return r;
    }

    // A 10x8 container that starts at (3, 5), with one unusable cell and items strewn about.
    static GameGridInventory Box()
    {
        var inv = new GameGridInventory { inventoryShape = new GridShape { box = true, minX = 3, minY = 5, w = 10, h = 8 } };
        inv.inventoryShape.cells.Add((9, 0));
        void Add(string id, string type, string s, int x, int y, int pad = 0) =>
            inv.childItems.Add(new GameItem { identifier = id, itemTypes = { type }, modifiedShape = Shape(s, x + 3 - pad, y + 5 - pad, pad), parentInventory = inv });
        Add("rifle", "WEAPON", "####/##..", 0, 0); Add("soup", "FOOD", "#/#", 5, 0); Add("pills", "MEDICAL", "##", 7, 1); Add("knife", "WEAPON", "###", 1, 3);
        Add("soup", "FOOD", "#/#", 9, 3); Add("pistol", "WEAPON", "##/#.", 5, 4, 1); Add("bandage", "MEDICAL", "##/##", 0, 6); Add("bread", "FOOD", "###", 6, 7);
        return inv;
    }

    static string State(GameGridInventory inv) => string.Join(";", inv.childItems.Select(i => $"{i.identifier}{i.modifiedShape.minX},{i.modifiedShape.minY},{i.modifiedShape.orientation}"));
    static int Rows(GameGridInventory inv) => inv.childItems.SelectMany(i => i.modifiedShape.World()).Max(c => c.y) - inv.inventoryShape.minY + 1;
    static bool Sound(GameGridInventory inv) => inv.childItems.All(i => inv.CheckInventorySlotStillValid(i, i.modifiedShape, i.state));

    public static int Run()
    {
        new ModEntry().Init(new ModManifest());
        Check(ModEntry.BudgetMs == 1000, "quality: normal by default");
        ModEntry.Quality!.Value = "something old"; Check(ModEntry.BudgetMs == 1000, "quality: an unknown saved value means normal");
        ModEntry.Quality.Value = ModEntry.Qualities[2]; Check(ModEntry.BudgetMs == 3000, "quality: best");
        ModEntry.Quality.Value = ModEntry.Qualities[0]; Check(ModEntry.BudgetMs == 300, "quality: fast");
        foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
        {
            var inv = Box(); string before = State(inv); int rows = Rows(inv);
            Sorter.Run(inv, mode);
            Check(Sound(inv) && Rows(inv) == 3, $"{mode}: {rows} rows became {Rows(inv)}, no overlaps");
            Check(inv.childItems.Count == 8 && !Sorter.Busy, $"{mode}: no item lost, ready for the next sort");
            Check(InventorySortHelper.Undo(inv) && State(inv) == before, $"{mode}: the game's undo brings the old layout back");
        }
        {
            var inv = Box(); inv.childItems[3].Pinned = true; inv.childItems[6].Locked = true;
            string At(int i) => $"{inv.childItems[i].modifiedShape.minX},{inv.childItems[i].modifiedShape.minY}"; string a = At(3), b = At(6);
            Sorter.Run(inv, PackMode.Compact);
            Check(a == At(3) && b == At(6) && Sound(inv), "pinned and locked items stay");
        }
        {
            var inv = Box(); var picky = inv.childItems[4]; var home = picky.modifiedShape;
            inv.Rule = (i, s) => i != picky || (s.minX == home.minX && s.minY == home.minY);
            string before = State(inv); Sorter.Run(inv, PackMode.Compact);
            Check(State(inv) != before && picky.modifiedShape.minX == home.minX && Sound(inv), "an item the game refuses to move stays, the rest is sorted");
        }
        {
            var inv = Box(); inv.Rule = (_, _) => false; string before = State(inv); Sorter.Run(inv, PackMode.Compact);
            Check(State(inv) == before && !Sorter.Busy, "when the game refuses everything, nothing moves");
        }
        {
            var inv = Box(); ModHelper.WhileSolving = () => inv.childItems.RemoveAt(0); Sorter.Run(inv, PackMode.Compact);
            Check(inv.childItems.Count == 7 && inv.childItems.Zip(Box().childItems.Skip(1)).All(p => p.First.modifiedShape.minX == p.Second.modifiedShape.minX), "an item taken out meanwhile: nothing moves");
        }
        {
            var inv = Box(); ModEntry.Rotate!.Value = false; Sorter.Run(inv, PackMode.Compact); ModEntry.Rotate.Value = true;
            Check(inv.childItems.All(i => i.modifiedShape.orientation == 0) && Sound(inv), "rotation can be turned off");
        }
        {
            var inv = Box(); inv.childItems[3].itemTypes = new() { "TOOL", "MACHINE" }; inv.childItems[6].identifier = "powerblock";
            string At(int i) => $"{inv.childItems[i].modifiedShape.minX},{inv.childItems[i].modifiedShape.minY}"; string a = At(3), b = At(6), before = State(inv);
            ModEntry.KeepMachines!.Value = true; Sorter.Run(inv, PackMode.Compact); ModEntry.KeepMachines.Value = false;
            Check(a == At(3) && b == At(6) && State(inv) != before && Sound(inv), "machines stay when the player wants it, the rest is sorted");
            Sorter.Run(inv, PackMode.Compact); Check(a != At(3) || b != At(6), "machines move otherwise");
            inv = Box(); inv.childItems[3].identifier = "wire_spooler"; inv.childItems[6].Tags.Add("MATERIAL_COMPACTOR_TOOL_TAG"); a = At(3); b = At(6);
            ModEntry.KeepMachines.Value = true; Sorter.Run(inv, PackMode.Compact); ModEntry.KeepMachines.Value = false;
            Check(a == At(3) && b == At(6) && Sound(inv) && ModLog.Lines.Any(l => l.Contains("Not seen as machines") && !l.Contains("wire_spooler")), "machines without the type MACHINE stay too, the log names the rest");
        }
        {   // the counter with nothing but ruined machines and a Current Converter on it
            foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
            {
                var inv = new GameGridInventory { inventoryShape = new GridShape { box = true, minX = 3, minY = 5, w = 18, h = 4 } };
                void Put(string id, string tag, int x, int y) => inv.childItems.Add(new GameItem { identifier = id, itemTypes = { "MACHINE" }, Tags = { tag }, modifiedShape = Shape("###/###", x + 3, y + 5), parentInventory = inv });
                Put("ruined_machine_small", "RUINED_MACHINE_V2_TAG", 0, 2); Put("ruined_machine_small", "RUINED_MACHINE_V2_TAG", 8, 0);
                Put("furnace", "BROKEN_MACHINE_TAG", 12, 1); Put("current_converter", "machinery", 15, 2); string before = State(inv);
                int had = ModLog.Lines.Count; ModEntry.KeepMachines!.Value = true; Sorter.Run(inv, mode); ModEntry.KeepMachines.Value = false;
                string log = string.Join(" ", ModLog.Lines.Skip(had).Where(l => l.Contains("Not seen as machines")));
                Check(State(inv) != before && Sound(inv) && new[] { "ruined_machine_small", "furnace", "current_converter" }.All(log.Contains), $"{mode}: ruined and broken machines and the Current Converter move even when machines stay");
            }
        }
        {
            var inv = Box(); int searches = 0; void Sort(PackMode m) { ModHelper.WhileSolving = () => searches++; Sorter.Run(inv, m); ModHelper.WhileSolving = null; }
            Sort(PackMode.ByType); string first = State(inv); Sort(PackMode.ByType); Sort(PackMode.ByType);
            Check(searches == 1 && State(inv) == first, "sorted again with nothing changed: not even searched");
            Sort(PackMode.Compact); Check(searches == 2, "the other way of sorting is searched");
            Sort(PackMode.Compact); inv.childItems[0].Pinned = true; Sort(PackMode.Compact); Check(searches == 3, "searched again after an item was pinned");
            InventorySortHelper.Undo(inv); Sort(PackMode.Compact); inv.childItems.RemoveAt(1); int had = searches; Sort(PackMode.Compact); Check(searches == had + 1, "searched again after an item was taken out");
            ModEntry.Quality!.Value = ModEntry.Qualities[1]; Sort(PackMode.Compact); ModEntry.Quality.Value = ModEntry.Qualities[0]; Check(searches == had + 2, "searched again with another quality");
        }
        {
            var mod = new ModEntry(); mod.OnEnable();
            string Said(Action act) { Toast.Detach(); Toast.Attach(new ToastView()); act(); return Toast.Text; }
            void Press() { UnityEngine.Input.Pressed = UnityEngine.KeyCode.K; Hotkey.Tick(); UnityEngine.Input.Pressed = UnityEngine.KeyCode.None; }
            var inv = Box(); string before = State(inv); RenderHandler.UnderMouse = inv;
            Press(); Check(State(inv) == before, "key: does nothing until the player picks one");
            ModHelper.BindKey!(UnityEngine.KeyCode.K); mod.OnDisable(); mod.OnEnable();   // the choice has to survive a restart
            void Quiet(string when, Action<bool> set) { set(true); string said = Said(Press); set(false); Check(State(inv) == before && said == "", "key: quiet " + when); }
            Quiet("while typing", v => StoreUIManager.Typing = v); Quiet("while a key is being picked", v => KeyBindHelper.SuppressHotkeys = v);
            Quiet("over the store's own windows", v => StoreUIManager.Instance.hoveringStoreUI = v); Quiet("in pin mode", v => ItemPinHelper.BlocksClicks = v);
            Quiet("in the options", v => StoreUIManager.Instance.gameOptionUIManager!.IsOpen = v); Quiet("while an item is dragged", v => ItemMouseDragHandler.current.IsDraggingItem = v);
            Quiet("while a tool is in hand", v => ItemSelectHandler.current.IsEquipped = v);
            Quiet("in the pause menu", v => StoreUIManager.Instance.escapeUIManager!.menuPanel = new() { activeInHierarchy = v });
            Check(Said(Press) == "" && State(inv) != before && Rows(inv) == 3 && Sound(inv), "key: sorts the container under the mouse, without a message");
            Check(Said(Press) == "msg_tidy", "message: already tidy");
            var other = Box(); before = State(other); RenderHandler.UnderMouse = other.childItems[2];
            Press(); Check(State(other) != before, "key: over an item, sorts the container it lies in");
            RenderHandler.UnderMouse = null; Check(Said(Press) == "msg_no_container", "message: no container under the mouse");
            string Run(GameGridInventory i) => Said(() => Sorter.Run(i, PackMode.Compact));
            Check(Run(new GameGridInventory { inventoryShape = Box().inventoryShape }) == "msg_nothing", "message: nothing to sort");
            InventorySortHelper.Sortable = false; Check(Run(Box()) == "msg_not_sortable", "message: the game does not sort this one"); InventorySortHelper.Sortable = true;
            var busy = Box(); before = State(busy); ModHelper.WhileSolving = () => ItemMouseDragHandler.current.IsDraggingItem = true;
            Check(Run(busy) == "msg_changed" && State(busy) == before, "message: an item is picked up meanwhile, nothing moves"); ItemMouseDragHandler.current.IsDraggingItem = false;
            var no = Box(); no.Rule = (_, _) => false; before = State(no); Run(no); Check(State(no) == before && Toast.Text != "", "message: the game refuses everything");
            ModEntry.Messages!.Value = false; Check(Run(new GameGridInventory { inventoryShape = Box().inventoryShape }) == "", "messages can be turned off"); ModEntry.Messages.Value = true;
            var view = new ToastView(); Toast.Attach(view); Toast.Show("hello"); var draw = HarmonyLib.AccessTools.Method(typeof(ToastView), "OnGUI");
            draw.Invoke(view, null); bool drawn = UnityEngine.GUI.Drawn.Contains("hello") && view.enabled; UnityEngine.Time.unscaledTime += 10; draw.Invoke(view, null);
            Check(drawn && !view.enabled, "message: drawn, then gone");
            ModEntry.KeySort!.Value = ModEntry.KeySorts[1]; Check(ModEntry.KeyMode == PackMode.ByType, "key: by type when chosen"); ModEntry.KeySort.Value = "something old"; Check(ModEntry.KeyMode == PackMode.Compact, "key: an unknown saved value means compact");
            mod.OnDisable(); Check(ModHelper.BindKey == null, "key: leaves the options with the mod");
        }
        {
            var inv = Box(); var menu = new ItemContextHandler(inv);
            OpenPatch.Postfix(menu, true); OpenPatch.Postfix(menu, true);
            var grid = (GridPixelElement)menu.Window.childElement!;
            string rows = string.Join(" ", Enumerable.Range(0, grid.gridHeight).Select(y => ((RichTextElement)grid.GetElement(0, y)!).text));
            Check(rows == "menu_compact menu_by_type vanilla0 vanilla1 vanilla2 vanilla3 vanilla4", "menu: two new rows once, the game's rows kept");
            Check(grid.GetElement(0, 0)!.widthPixels == grid.GetElement(0, 2)!.widthPixels && menu.Window.widthPixels == 104, "menu: our rows are as wide as the game's, the window keeps its width");
            Check(ClickPatch.Prefix(menu, (RichTextElement)grid.GetElement(0, 2)!), "menu: the game handles its own rows");
            string before = State(inv);
            Check(!ClickPatch.Prefix(menu, (RichTextElement)grid.GetElement(0, 1)!) && State(inv) != before && !menu.Window.Visible, "menu: our row sorts and closes the menu");
        }
        {
            // The real Harmony, applied the way the game's loader does it.
            var harmony = new HarmonyLib.Harmony("test"); harmony.PatchAll(typeof(ModEntry).Assembly);
            var inv = Box(); var menu = new ItemContextHandler(inv); string before = State(inv);
            HarmonyLib.AccessTools.Method(typeof(ItemContextHandler), "OnEventInit").Invoke(menu, null);
            var grid = (GridPixelElement)menu.Window.childElement!;
            var click = HarmonyLib.AccessTools.Method(typeof(ItemContextHandler), "TriggerButton");
            string Colors() => string.Join(" ", new[] { 0, 1 }.Select(y => ((RichTextElement)grid.GetElement(0, y)!).color));
            void Hover(object? row) => HarmonyLib.AccessTools.Method(typeof(ItemContextHandler), "UpdateSelectButtonColor").Invoke(menu, new[] { row });
            string fresh = Colors(); Hover(grid.GetElement(0, 1)); string second = Colors(); Hover(grid.GetElement(0, 3)); string vanilla = Colors();
            Hover(grid.GetElement(0, 0)); string first = Colors(); HarmonyLib.AccessTools.Method(typeof(ItemContextHandler), "ResetButtonColor").Invoke(menu, null);
            Check(fresh == "LightTurquoise LightTurquoise" && second == "LightTurquoise White" && vanilla == fresh && first == "White LightTurquoise" && Colors() == fresh,
                "menu: our rows are turquoise, and light under the mouse like the game's");
            click.Invoke(menu, new object[] { grid.GetElement(0, 3)! }); bool own = menu.Vanilla == 1 && State(inv) == before;
            click.Invoke(menu, new object[] { grid.GetElement(0, 0)! });
            Check(own && menu.Vanilla == 1 && State(inv) != before, "Harmony patches apply and route the clicks");
            harmony.UnpatchAll("test");
        }
        {   // last: after such a failure the mod leaves the menu alone until the next start
            var menu = new ItemContextHandler(Box()); var old = menu.Window.childElement; GridPixelElement.FailNext = true;
            OpenPatch.Postfix(menu, true);
            Check(menu.Window.childElement == old && Enumerable.Range(0, 5).All(y => ((GridPixelElement)old!).GetElement(0, y) != null), "menu: when a row does not fit, the game's menu is restored");
        }
        Console.WriteLine(string.Join("\n", ModLog.Lines.Distinct().Select(l => "  log: " + l.Split('\n')[0])));
        return _bad;
    }
}
