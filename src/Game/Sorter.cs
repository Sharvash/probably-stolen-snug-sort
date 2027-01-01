using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SnugSort.Core;

namespace SnugSort
{
    /// <summary>Reads a container, lets the packer work in the background, then moves everything or nothing.</summary>
    internal static class Sorter
    {
        private const int MaxRetries = 8;
        private static readonly System.Reflection.MethodInfo Anchored =
            AccessTools.Method(typeof(InventorySortHelper), "IsAnchored", new[] { typeof(GameItem) });
        private static readonly System.Reflection.FieldInfo UndoStore = AccessTools.Field(typeof(InventorySortHelper), "undoSnapshots");
        internal static bool Busy { get; private set; }

        private sealed class Refused : Exception
        {
            public readonly GameItem Item;
            public Refused(GameItem item) : base("The game refused the new place of " + item.identifier) { Item = item; }
        }

        private sealed class Movable
        {
            public GameItem Item = null!;
            public GridShape Shape = null!;
            public PackItem Model = null!;
        }

        private sealed class Snapshot
        {
            public GameGridInventory Inventory = null!;
            public int OriginX, OriginY;
            public readonly List<(GameItem item, GridShape shape)> All = new List<(GameItem item, GridShape shape)>();
            public readonly List<Movable> Movables = new List<Movable>();
            /// <summary>What may move, also when the game has refused it a new place in this sort.</summary>
            public readonly HashSet<GameItem> Loose = new HashSet<GameItem>();
            public readonly PackProblem Problem = new PackProblem();
        }

        /// <summary>How the last sort left a container, and with which settings.</summary>
        private sealed class Sorted
        {
            public string Settings = "";
            public List<(GameItem item, GridShape shape)> All = new List<(GameItem item, GridShape shape)>();
            public HashSet<GameItem> Loose = new HashSet<GameItem>();
        }

        // Weak: a container that the game drops is not kept alive by this.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameGridInventory, Sorted> Last =
            new System.Runtime.CompilerServices.ConditionalWeakTable<GameGridInventory, Sorted>();

        private static string Settings(PackMode mode) => $"{mode} {ModEntry.BudgetMs} {ModEntry.Rotate?.Value} {ModEntry.KeepMachines?.Value}";

        /// <summary>The search is random and limited by time, so it could find another layout that is just as good and move everything again.</summary>
        private static bool AlreadySorted(Snapshot s, PackMode mode) =>
            Last.TryGetValue(s.Inventory, out Sorted? last) && last!.Settings == Settings(mode) && last.All.Count == s.All.Count && last.Loose.SetEquals(s.Loose) &&
            !s.All.Where((e, i) => !ReferenceEquals(e.item, last.All[i].item) || !SameShape(e.shape, last.All[i].shape)).Any();

        private static void RememberSorted(Snapshot s, PackMode mode)
        {
            Last.Remove(s.Inventory);
            Last.Add(s.Inventory, new Sorted { Settings = Settings(mode), Loose = s.Loose, All = s.All.Select(e => (e.item, e.item.modifiedShape.Clone())).ToList() });
        }

        internal static void Run(GameGridInventory inventory, PackMode mode)
        {
            if (Busy) return;
            Start(inventory, mode, new HashSet<GameItem>());
        }

        private static void Start(GameGridInventory inventory, PackMode mode, HashSet<GameItem> keep)
        {
            Busy = true;
            bool started = false;
            try
            {
                if (!InventorySortHelper.MaySort(inventory) || !InventorySortHelper.CanSort(inventory)) { Toast.Show("msg_not_sortable"); return; }
                Snapshot? snapshot = Read(inventory, keep);
                if (snapshot == null) { Toast.Show("msg_too_wide"); return; }
                if (snapshot.Movables.Count == 0) { Toast.Show("msg_nothing"); return; }
                if (keep.Count == 0 && AlreadySorted(snapshot, mode)) { Toast.Show("msg_tidy"); return; }
                int budget = ModEntry.BudgetMs;
                PackResult? result = null;
                long spent = 0;
                Exception? error = null;
                // The background part sees only plain numbers, never a game object.
                PackProblem problem = snapshot.Problem;
                started = ModHelper.RunInBackground(ModEntry.Id, token =>
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    try { result = Packer.Settle(problem, mode, budget, () => token.IsCancellationRequested); spent = clock.ElapsedMilliseconds; }
                    catch (Exception ex) { error = ex; }
                }, onFinished: () => Finish(snapshot, mode, keep, result, error, $"{spent} of {budget} ms"));
                if (!started) Toast.Show("msg_failed");
            }
            catch (Exception ex) { Toast.Show("msg_failed"); ModEntry.Log?.Error("Sorting did not start, nothing was moved: " + ex); }
            finally { if (!started) Busy = false; }
        }

        private static void Finish(Snapshot snapshot, PackMode mode, HashSet<GameItem> keep, PackResult? result, Exception? error, string time)
        {
            Busy = false;
            if (error != null || result == null) { Toast.Show("msg_failed"); ModEntry.Log?.Error("Sorting failed, nothing was moved: " + error); return; }
            try
            {
                if (Hotkey.Dragging() || !StillSame(snapshot)) { Toast.Show("msg_changed"); ModEntry.Log?.Log("The container changed while sorting, nothing was moved."); return; }
                if (!result.Improved) { RememberSorted(snapshot, mode); Toast.Show("msg_tidy"); ModEntry.Log?.Log($"{mode}: already as tidy as it gets ({result.Before}), {result.Tries} tries, {time}."); return; }
                Apply(snapshot, result.Spots);
                RememberUndo(snapshot);
                RememberSorted(snapshot, mode);
                if (ModEntry.KeepMachines?.Value ?? false)   // shows which machine the rule does not know yet
                    ModEntry.Log?.Log("Not seen as machines: " + string.Join(", ", snapshot.Movables.Select(m => $"{m.Item.identifier} [{string.Join(" ", Types(m.Item))}]").Distinct()));
                ModEntry.Log?.Log($"{mode}: {result.Before} -> {result.After}, {result.Tries} tries, {time}.");
            }
            catch (Refused refused) when (keep.Count < MaxRetries && keep.Add(refused.Item))
            {
                // A rule of the game that the grid does not show. The item stays where it is, the rest is sorted around it.
                ModEntry.Log?.Log(refused.Message + "; sorting around it.");
                Start(snapshot.Inventory, mode, keep);
            }
            catch (Exception ex) { Toast.Show("msg_failed"); ModEntry.Log?.Error("Sorting was undone: " + ex); }
        }

        private static Snapshot? Read(GameGridInventory inventory, HashSet<GameItem> keep)
        {
            GridShape box = inventory.inventoryShape;
            int width = box.width, height = box.height;
            if (width > Packer.MaxWidth) { ModEntry.Log?.Warning($"Containers wider than {Packer.MaxWidth} cells are not supported."); return null; }
            var s = new Snapshot { Inventory = inventory, OriginX = box.minX, OriginY = box.minY };
            var used = new ulong[height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    if (box.Get(x + box.minX, y + box.minY) != 0) used[y] |= 1UL << x;
            var blocked = (ulong[])used.Clone();
            bool rotate = ModEntry.Rotate?.Value ?? true, keepMachines = ModEntry.KeepMachines?.Value ?? false;
            foreach (GameItem item in inventory.childItems)
            {
                GridShape shape = item.modifiedShape.Clone();
                s.All.Add((item, shape));
                ulong[] rows = Cells(shape, out int dx, out int dy);
                if (rows.Length == 0) continue;   // takes no room
                int left = shape.minX + dx - box.minX, top = shape.minY + dy - box.minY;
                bool sound = Mark(rows, left, top, width, used);
                string[] types = Types(item);
                bool loose = sound && !IsFixed(item, inventory) && !(keepMachines && IsMachine(item, types));
                if (loose) s.Loose.Add(item);
                if (!loose || keep.Contains(item))
                {
                    Mark(rows, left, top, width, blocked);
                    continue;
                }
                s.Movables.Add(new Movable
                {
                    Item = item, Shape = shape,
                    Model = new PackItem
                    {
                        Id = item.identifier, Type = ItemKinds.Pick(types, item.contentWindow != null), Start = new Spot(0, left, top),
                        Poses = Poses(shape, rows, rotate && !types.Contains("SUPPLY_CRATE")),
                    },
                });
            }
            s.Problem.Width = width; s.Problem.Height = height; s.Problem.Blocked = blocked;
            s.Problem.Items = s.Movables.Select(m => m.Model).ToArray();
            return s;
        }

        private static bool IsFixed(GameItem item, GameGridInventory inventory) =>
            !ReferenceEquals(item.parentInventory, inventory) || !item.MayRemove() || (bool)Anchored.Invoke(null, new object[] { item })!;

        // Not every machine has the type MACHINE. The Scrap Compactor, Parts Organizer and Wire Spooler share the first tag.
        private static readonly string[] MachineTags =
        {
            "MATERIAL_COMPACTOR_TOOL_TAG", "STANDARD_MACHINE_TAG", "MACHINE_RECHARGABLE_TAG", "machinery", "machinery_drawn_power",
        };
        // These do not work, so they have no use for their neighbours, whatever their type says.
        private static readonly string[] WreckTags = { "BROKEN_MACHINE_TAG", "RUINED_MACHINE_V2_TAG" };
        // Devices whose type or tag is not known for certain.
        private static readonly HashSet<string> MachineIds = new HashSet<string>
        {
            "powerblock", "scrap_compactor", "parts_organizer", "wire_spooler", "ammo_press", "animal_cage", "auto_butcher", "blender",
            "bottle_printer", "box_dispenser", "chem_finisher", "deconstructor", "evaporator", "gutterflow_press",
            "heating_plate", "hydroponic", "intake_hopper", "outlet_hopper", "makeshift_reactor", "mirage_generator", "module_programmer",
            "module_programmer_hypertech", "plant_analyser",
            "plant_dna_manipulator", "printer", "ras", "ras_water_tank", "recycler", "repackager", "spectral_analyser", "storage_coordinator",
            "vacuum_robot", "vending_fountain", "vending_fountain_core", "vending_machine", "vending_machine_core", "water_tank",
        };

        // The Current Converter goes into a machine in place of a battery: where it lies in a container does not matter.
        private static bool IsMachine(GameItem item, string[] types) =>
            item.identifier != "current_converter" && !WreckTags.Any(tag => item.IsTag(tag)) &&
            (types.Any(t => t == "MACHINE" || t == "MACHINERY" || t == "ENERGY_ARRAY") || MachineIds.Contains(item.identifier) || MachineTags.Any(tag => item.IsTag(tag)));

        private static string[] Types(GameItem item)
        {
            var types = new List<string>();
            if (item.itemTypes != null) foreach (string type in item.itemTypes) if (!string.IsNullOrWhiteSpace(type)) types.Add(type.Trim());
            return types.ToArray();
        }

        /// <summary>Marks the cells; false when some are outside, or were taken already.</summary>
        private static bool Mark(ulong[] rows, int left, int top, int width, ulong[] board)
        {
            bool free = true;
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < 64; x++)
                {
                    if ((rows[y] >> x & 1) == 0) continue;
                    int xx = left + x, yy = top + y;
                    if (xx < 0 || yy < 0 || xx >= width || yy >= board.Length) { free = false; continue; }
                    if ((board[yy] >> xx & 1) != 0) free = false;
                    board[yy] |= 1UL << xx;
                }
            return free;
        }

        /// <summary>The occupied cells without empty borders; (dx, dy) is where they begin inside the game's shape.</summary>
        private static ulong[] Cells(GridShape shape, out int dx, out int dy)
        {
            var cells = new List<(int x, int y)>();
            for (int y = 0; y < shape.globalHeight; y++)
                for (int x = 0; x < shape.globalWidth; x++)
                    if (shape.Get(shape.minX + x, shape.minY + y) != 0) cells.Add((x, y));
            dx = dy = 0;
            if (cells.Count == 0) return Array.Empty<ulong>();
            int left = dx = cells.Min(c => c.x), top = dy = cells.Min(c => c.y);
            var rows = new ulong[cells.Max(c => c.y) - top + 1];
            foreach (var c in cells) rows[c.y - top] |= 1UL << (c.x - left);
            return rows;
        }

        private static Pose[] Poses(GridShape shape, ulong[] current, bool rotate)
        {
            var poses = new List<Pose> { new Pose(shape.orientation, current) };   // first, so that ties keep it
            for (int o = 0; rotate && o < 4; o++)
            {
                var pose = new Pose(o, Cells(new GridShapeBuilder(shape).SetOrientation(o).SetPosition(0, 0).Build(), out _, out _));
                if (!poses.Any(p => p.SameCells(pose))) poses.Add(pose);
            }
            return poses.ToArray();
        }

        private static bool SameShape(GridShape a, GridShape b) =>
            a.minX == b.minX && a.minY == b.minY && a.orientation == b.orientation && a.flipped == b.flipped &&
            a.globalWidth == b.globalWidth && a.globalHeight == b.globalHeight;

        private static bool StillSame(Snapshot s)
        {
            if (!InventorySortHelper.MaySort(s.Inventory) || !InventorySortHelper.CanSort(s.Inventory)) return false;
            if (s.Inventory.childItems.Count != s.All.Count) return false;
            for (int i = 0; i < s.All.Count; i++)
                if (!ReferenceEquals(s.Inventory.childItems[i], s.All[i].item) || !SameShape(s.All[i].item.modifiedShape, s.All[i].shape)) return false;
            return s.Movables.All(m => !IsFixed(m.Item, s.Inventory));
        }

        private static void Apply(Snapshot s, Spot[] spots)
        {
            List<GameItem> moving = s.Movables.Select(m => m.Item).ToList();
            var targets = new List<GridShape>();
            for (int i = 0; i < s.Movables.Count; i++)
            {
                Movable m = s.Movables[i];
                Pose pose = m.Model.Poses[spots[i].Pose];
                GridShapeBuilder builder = new GridShapeBuilder(m.Shape).SetOrientation(pose.Orientation);
                Cells(builder.SetPosition(0, 0).Build(), out int dx, out int dy);
                GridShape target = builder.SetPosition(s.OriginX + spots[i].X - dx, s.OriginY + spots[i].Y - dy).Build();
                if (!s.Inventory.CheckShapePlacement(m.Item, target, moving)) throw new Refused(m.Item);
                targets.Add(target);
            }
            try
            {
                for (int i = 0; i < targets.Count; i++) s.Movables[i].Item.modifiedShape = targets[i];
                // Only now: this check looks at where the other items are.
                foreach (Movable m in s.Movables)
                    if (!s.Inventory.CheckInventorySlotStillValid(m.Item, m.Item.modifiedShape, m.Item.state)) throw new Refused(m.Item);
                Redraw(s.Inventory);
                for (int i = 0; i < targets.Count; i++)
                    if (!SameShape(s.Movables[i].Item.modifiedShape, targets[i])) throw new InvalidOperationException("The game moved " + s.Movables[i].Item.identifier);
            }
            catch
            {
                foreach (var (item, shape) in s.All) item.modifiedShape = shape.Clone();
                Redraw(s.Inventory);
                throw;
            }
        }

        private static void Redraw(GameGridInventory inventory)
        {
            inventory.Validate();
            inventory.ForceRecomputeDynamicBackground();
        }

        /// <summary>Puts the old layout where the game keeps its own, so that its "Undo sort" works.</summary>
        private static void RememberUndo(Snapshot s)
        {
            if (UndoStore?.GetValue(null) is Dictionary<GameGridInventory, List<(GameItem item, GridShape shape)>> store)
                store[s.Inventory] = s.All.Select(e => (e.item, e.shape.Clone())).ToList();
            else ModEntry.Log?.Warning("Undo is not available: the game stores it differently now.");
        }
    }
}
