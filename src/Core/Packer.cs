using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SnugSort.Core
{
    public enum PackMode { Compact, ByType }

    /// <summary>One way to lay an item down: a bit mask per row, bit 0 is the leftmost cell.</summary>
    public sealed class Pose
    {
        public readonly int Orientation;
        public readonly int Width, Height, Area;
        public readonly ulong[] Rows;
        /// <summary>The cells around the item, from the row above it to the row below: when it lies at column 0, and at column 1.</summary>
        internal readonly ulong[] RimAtEdge, Rim;
        /// <summary>How many cells are around it, and how many of them are above its top row or left of its first column.</summary>
        internal readonly int RimCells, Above, LeftOf;
        /// <summary>Neighbouring pairs among its own cells, and the pieces it consists of.</summary>
        internal readonly int Pairs, Pieces;
        internal readonly bool IsRectangle;

        public Pose(int orientation, ulong[] rows)
        {
            Orientation = orientation;
            Rows = rows;
            Height = rows.Length;
            ulong all = 0;
            foreach (ulong row in rows) { all |= row; Area += Bits.Count(row); }
            while (all != 0) { Width++; all >>= 1; }
            IsRectangle = Area == Width * Height;
            RimAtEdge = Around(rows, 0); Rim = Around(rows, 1);
            Above = Bits.Count(rows[0]);
            foreach (ulong row in rows) LeftOf += (int)(row & 1);
            // Counted without shifting to column 1, where an item 64 cells wide would lose cells.
            RimCells = LeftOf;
            foreach (ulong row in RimAtEdge) RimCells += Bits.Count(row);
            Pairs = Bits.Pairs(rows, 0, Height);
            Pieces = Bits.Pieces(rows, 0, Height, new ulong[Height], new ulong[Height]);
        }

        private static ulong[] Around(ulong[] rows, int x)
        {
            var rim = new ulong[rows.Length + 2];
            for (int r = -1; r <= rows.Length; r++)
            {
                ulong mid = r >= 0 && r < rows.Length ? rows[r] << x : 0;
                ulong up = r + 1 < rows.Length ? rows[r + 1] << x : 0;
                ulong down = r > 0 ? rows[r - 1] << x : 0;
                rim[r + 1] = ((mid << 1) | (mid >> 1) | up | down) & ~mid;
            }
            return rim;
        }

        public bool SameCells(Pose other) => Rows.SequenceEqual(other.Rows);
    }

    public sealed class PackItem
    {
        public string Id = "";
        public string Type = "";
        public Pose[] Poses = Array.Empty<Pose>();
        public Spot Start;
    }

    public struct Spot
    {
        public int Pose, X, Y;
        public Spot(int pose, int x, int y) { Pose = pose; X = x; Y = y; }
    }

    public sealed class PackProblem
    {
        public int Width, Height;
        /// <summary>Cells that cannot be used: walls and items that must stay where they are.</summary>
        public ulong[] Blocked = Array.Empty<ulong>();
        public PackItem[] Items = Array.Empty<PackItem>();
    }

    public sealed class PackResult
    {
        public Spot[] Spots = Array.Empty<Spot>();
        /// <summary>False when nothing better than the current layout was found; Spots is then that layout.</summary>
        public bool Improved;
        public Stats Before, After;
        public int Tries;
    }

    public struct Stats
    {
        public bool Complete;
        public int Rows, LargestFree, TypeBlocks, IdBlocks;
        /// <summary>Free cells outside the place kept for them (see Packer.Targets), and how many rows above the bottom they are.</summary>
        public int Stray, StrayRows;
        /// <summary>Items that lie across to most others of their name.</summary>
        public int Across;
        /// <summary>How much of the free space items of common sizes could use. Only set for the first and the final layout.</summary>
        public int Room;
        /// <summary>Cost guides the search, which may pass through layouts with holes. Rank picks the result: fewest holes first.</summary>
        public double Cost, Rank;
        public override string ToString() => $"rows={Rows} holes={Stray} room={Room} largestFree={LargestFree} typeBlocks={TypeBlocks} idBlocks={IdBlocks} across={Across}";
    }

    internal static class Bits
    {
        public static int Count(ulong v)
        {
            v -= (v >> 1) & 0x5555555555555555UL;
            v = (v & 0x3333333333333333UL) + ((v >> 2) & 0x3333333333333333UL);
            v = (v + (v >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
            return (int)((v * 0x0101010101010101UL) >> 56);
        }
        public static int Lowest(ulong v) => Count((v & (~v + 1)) - 1);
        public static ulong Low(int n) => n >= 64 ? ulong.MaxValue : (1UL << n) - 1;

        /// <summary>Where a run of n free cells begins.</summary>
        public static ulong Runs(ulong free, int n)
        {
            int have = 1;
            for (; have * 2 <= n; have *= 2) free &= free >> have;
            return have < n ? free & (free >> (n - have)) : free;
        }

        /// <summary>Neighbouring cells on a board: more of them means rounder groups.</summary>
        public static int Pairs(ulong[] board, int at, int height)
        {
            int sum = 0;
            ulong above = 0;
            for (int end = at + height; at < end; at++)
            {
                ulong row = board[at];
                if (row != 0)
                {
                    sum += Count(row & (row >> 1));
                    if ((row & above) != 0) sum += Count(row & above);
                }
                above = row;
            }
            return sum;
        }

        /// <summary>Into how many pieces the cells of a board fall. The last two arrays are scratch space.</summary>
        public static int Pieces(ulong[] board, int at, int height, ulong[] left, ulong[] fill)
        {
            Array.Copy(board, at, left, 0, height);
            int pieces = 0;
            for (int first = 0; first < height; first++)
                while (left[first] != 0)
                {
                    pieces++;
                    Array.Clear(fill, 0, height);
                    fill[first] = Spread(left[first] & (~left[first] + 1), left[first]);
                    left[first] &= ~fill[first];
                    // Down and up in turn, until a whole pass finds nothing new.
                    bool down = true, grew = true;
                    for (int pass = 0; grew || pass < 2; pass++, down = !down)
                    {
                        grew = false;
                        for (int k = 1; k < height; k++)
                        {
                            int y = down ? k : height - 1 - k;
                            ulong next = fill[down ? y - 1 : y + 1] & left[y];
                            if (next == 0) continue;
                            next = Spread(next, left[y]);
                            fill[y] |= next; left[y] &= ~next; grew = true;
                        }
                    }
                }
            return pieces;
        }

        private static ulong Spread(ulong cells, ulong within)
        {
            while (true)
            {
                ulong next = (cells | (cells << 1) | (cells >> 1)) & within;
                if (next == cells) return cells;
                cells = next;
            }
        }
    }

    /// <summary>
    /// Places items one by one in some order, each at its best free spot, and searches for the order that leaves the
    /// least waste (simulated annealing). Works on plain data only, so it can run off the main thread.
    /// </summary>
    public sealed class Packer
    {
        public const int MaxWidth = 63;

        private readonly PackProblem _p;
        private readonly PackMode _mode;
        private readonly int _w, _h, _n;
        private readonly int[] _type, _id, _area;
        private readonly ulong _full;
        private readonly ulong[] _occ;      // cells an item should not be put on: the taken ones and the place kept free
        private readonly ulong[] _solid;    // cells that are really taken
        private readonly ulong[] _target;   // where the free cells should end up
        private readonly (int w, int h)[] _sizes;
        private readonly Groups _byType, _byId;
        private readonly int[] _kind;       // items of the same kind can stand in for each other
        private readonly int[][] _turned;   // for each pose of an item the one a quarter turn further, -1 when it has none
        private readonly int[] _lying, _standing;   // the placed items of each name that are wider than high, and higher than wide
        private readonly bool _canTurn;
        private bool _polish;       // start from a finished layout and only rearrange it
        private readonly ulong[] _left, _fill, _fits;
        private readonly Stack<Plan> _spare = new Stack<Plan>();
        private uint _seed = 2463534242;
        private int _roomFloor;     // layouts with less room than this are not taken as a result

        private sealed class Plan
        {
            public readonly int[] Order;
            public readonly int[] Pose;   // -1: any
            public double Touch, Kin;
            /// <summary>The layout this plan led to.</summary>
            public readonly Spot[] Spots;
            public Stats Stats;

            public Plan(int n) { Order = new int[n]; Pose = new int[n]; Spots = new Spot[n]; }

            public void CopyFrom(Plan other)
            {
                Array.Copy(other.Order, Order, Order.Length); Array.Copy(other.Pose, Pose, Pose.Length); Array.Copy(other.Spots, Spots, Spots.Length);
                Touch = other.Touch; Kin = other.Kin; Stats = other.Stats;
            }
        }

        /// <summary>The items of each type (or name) on a board of their own, and how well each group holds together.</summary>
        private sealed class Groups
        {
            public readonly int[] Of;           // the group of each item
            public readonly ulong[] Rows;       // the boards, one after another
            public readonly int[] Placed, Pieces, Pairs;
            private readonly int[] _only;       // the group's only item, -1 when there are more
            private readonly int _h;

            public Groups(int[] of, int count, int height)
            {
                Of = of; _h = height;
                Rows = new ulong[count * height]; Placed = new int[count]; Pieces = new int[count]; Pairs = new int[count]; _only = new int[count];
                for (int g = 0; g < count; g++) _only[g] = -2;
                for (int i = 0; i < of.Length; i++) _only[of[i]] = _only[of[i]] == -2 ? i : -1;
            }

            public int Count => Placed.Length;
            public void Clear() { Array.Clear(Rows, 0, Rows.Length); Array.Clear(Placed, 0, Placed.Length); }

            /// <summary>Counts the pieces of a group again, and its pairs if asked to. A single item is always the same.</summary>
            public void Rate(int g, bool pairs, PackItem[] items, Spot[] spots, ulong[] left, ulong[] fill)
            {
                if (Placed[g] == 0) { Pieces[g] = Pairs[g] = 0; return; }
                if (_only[g] >= 0) { Pose pose = items[_only[g]].Poses[spots[_only[g]].Pose]; Pieces[g] = pose.Pieces; Pairs[g] = pose.Pairs; return; }
                Pieces[g] = Bits.Pieces(Rows, g * _h, _h, left, fill);
                if (pairs) Pairs[g] = Bits.Pairs(Rows, g * _h, _h);
            }
        }

        public Packer(PackProblem problem, PackMode mode)
        {
            if (problem.Width < 1 || problem.Width > MaxWidth || problem.Height < 1) throw new ArgumentException("Unsupported container size.");
            _p = problem; _mode = mode;
            _w = problem.Width; _h = problem.Height; _n = problem.Items.Length;
            _full = Bits.Low(_w);
            _type = Number(problem.Items.Select(i => i.Type), out int types);
            _id = Number(problem.Items.Select(i => i.Id), out int ids);
            _area = problem.Items.Select(i => i.Poses[0].Area).ToArray();
            _occ = new ulong[_h]; _solid = new ulong[_h]; _target = new ulong[_h];
            _sizes = new[] { (2, 2), (3, 2), (3, 3), (4, 2), (4, 3) }
                .Concat(problem.Items.Select(i => (Math.Max(i.Poses[0].Width, i.Poses[0].Height), Math.Min(i.Poses[0].Width, i.Poses[0].Height)))).Distinct().ToArray();
            _byType = new Groups(_type, types, _h); _byId = new Groups(_id, ids, _h);
            _left = new ulong[_h]; _fill = new ulong[_h]; _fits = new ulong[_h];
            _lying = new int[ids]; _standing = new int[ids];
            _turned = problem.Items.Select(i => i.Poses.Select(p => { ulong[] t = QuarterTurn(p); return Array.FindIndex(i.Poses, o => o.Rows.SequenceEqual(t)); }).ToArray()).ToArray();
            _canTurn = problem.Items.Any(i => i.Poses.Length > 1);
            _kind = new int[_n];
            for (int i = 0; i < _n; i++) { int k = 0; while (!Alike(k, i)) k++; _kind[i] = k; }
        }

        private static ulong[] QuarterTurn(Pose p)
        {
            if (p.Height > MaxWidth) return Array.Empty<ulong>();   // would not fit into a row
            var rows = new ulong[p.Width];
            for (int y = 0; y < p.Height; y++)
                for (int x = 0; x < p.Width; x++)
                    if ((p.Rows[y] >> x & 1) != 0) rows[x] |= 1UL << (p.Height - 1 - y);
            return rows;
        }

        private bool Alike(int a, int b)
        {
            if (a == b) return true;
            if (_type[a] != _type[b] || _id[a] != _id[b]) return false;
            Pose[] p = _p.Items[a].Poses, q = _p.Items[b].Poses;
            if (p.Length != q.Length) return false;
            for (int k = 0; k < p.Length; k++) if (!p[k].SameCells(q[k])) return false;
            return true;
        }

        private static int[] Number(IEnumerable<string> keys, out int count)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var result = keys.Select(k => { if (!seen.TryGetValue(k, out int v)) seen[k] = v = seen.Count; return v; }).ToArray();
            count = seen.Count;
            return result;
        }

        private int Next(int n) { _seed ^= _seed << 13; _seed ^= _seed >> 17; _seed ^= _seed << 5; return (int)(_seed % (uint)n); }
        private double NextDouble() => Next(1 << 24) / (double)(1 << 24);

        /// <summary>The search for one target, which can be continued later.</summary>
        private sealed class Attempt
        {
            public ulong[] Target = Array.Empty<ulong>();
            /// <summary>Free cells that do not fit into the target. With no more stray cells than that, the target is reached.</summary>
            public int Spare;
            /// <summary>What the free cells are worth when the target is reached: their room times the bonus for a tidy look.</summary>
            public double Promise, Bonus;
            public PackResult Result = new PackResult();
            public Plan? Best, Current;
            public double CurrentCost = double.MaxValue;
            public bool Reached => Result.After.Stray <= Spare;
        }

        // Free cells in one piece look tidier than a slightly roomier layout with holes.
        private const double Tidy = 1.1;
        // Full rows look tidier still, so a block has to be clearly better than they are.
        private const double FullRows = Tidy * 1.1;

        /// <summary>
        /// Solves again from each result until nothing gets better or the time is up. Otherwise the player's next sort of the
        /// same container would do that and move everything once more. Only the first time searches from scratch, the others
        /// rearrange what is there. A layout that is not clearly better is not worth moving for.
        /// </summary>
        public static PackResult Settle(PackProblem problem, PackMode mode, int budgetMs, Func<bool>? cancelled = null)
        {
            var clock = Stopwatch.StartNew();
            PackResult result = new Packer(problem, mode).Solve(budgetMs, cancelled: cancelled);
            Stats before = result.Before;
            int tries = result.Tries;
            bool improved = result.Improved;
            PackItem[] current = problem.Items;
            while (result.Improved && !(cancelled != null && cancelled()))
            {
                int left = budgetMs - (int)clock.ElapsedMilliseconds;
                if (left < 20) break;
                current = Turned(current, result.Spots);
                var next = new PackProblem
                {
                    Width = problem.Width, Height = problem.Height, Blocked = problem.Blocked,
                    Items = current,
                };
                result = new Packer(next, mode) { _polish = true }.Solve(left, cancelled: cancelled);
                tries += result.Tries;
            }
            Stats after = result.After;
            // In a large container there is always some small thing left to gain, and everything would move for it. The limit must
            // stay low all the same: sorting by type after a compact sort often gains little else than a few groups.
            int gain = before.IdBlocks - after.IdBlocks + before.Across - after.Across + (mode == PackMode.ByType ? 2 * (before.TypeBlocks - after.TypeBlocks) : 0);
            bool better = after.Stray < before.Stray || after.Room > before.Room || after.Rows < before.Rows || gain >= Math.Min(3, Math.Max(1, problem.Items.Length / 15));
            if (!improved || !better)
                return new PackResult { Spots = problem.Items.Select(i => i.Start).ToArray(), Before = before, After = before, Tries = tries };
            // The poses were put in another order on the way: back to the caller's.
            Spot[] spots = result.Spots.Select((s, i) => new Spot(Array.IndexOf(problem.Items[i].Poses, current[i].Poses[s.Pose]), s.X, s.Y)).ToArray();
            return new PackResult { Spots = spots, Improved = true, Before = before, After = after, Tries = tries };
        }

        /// <summary>The items as the next sort would read them: the pose they lie in now comes first, then the others by orientation.</summary>
        private static PackItem[] Turned(PackItem[] items, Spot[] spots) => items.Select((item, i) =>
        {
            Pose now = item.Poses[spots[i].Pose];
            return new PackItem
            {
                Id = item.Id, Type = item.Type, Start = new Spot(0, spots[i].X, spots[i].Y),
                Poses = new[] { now }.Concat(item.Poses.Where(p => p != now).OrderBy(p => p.Orientation)).ToArray(),
            };
        }).ToArray();

        public PackResult Solve(int budgetMs, int maxTries = int.MaxValue, Func<bool>? cancelled = null)
        {
            var clock = Stopwatch.StartNew();
            bool Stop() => cancelled != null && cancelled();
            Spot[] start = _p.Items.Select(i => i.Start).ToArray();
            List<Attempt> attempts = Targets();
            Attempt? best = null;
            int tries = 0;
            double bestValue = double.MinValue, until = budgetMs * 0.6;
            const int rounds = 6;
            for (int round = 0; round < rounds; round++)
            {
                // The most promising place for the free cells comes first. Those that cannot beat the best layout so far are left out.
                List<Attempt> open = attempts.Where(a => !a.Reached || round == 0).Where(a => best == null || a.Promise > bestValue + 1e-9).ToList();
                for (int i = 0; i < open.Count; i++)
                {
                    Attempt a = open[i];
                    if (best != null && (a.Promise <= bestValue + 1e-9 || clock.Elapsed.TotalMilliseconds >= until || Stop())) continue;
                    Aim(a.Target);
                    if (round == 0) { Stats now = Measure(start); a.Result = new PackResult { Spots = start, Before = now, After = now }; }
                    else if (round % 2 == 0) { a.Best = null; a.Current = null; a.CurrentCost = double.MaxValue; }   // a fresh start now and then
                    double from = clock.Elapsed.TotalMilliseconds, share = (until * (round + 1) / rounds - from) / (open.Count - i);
                    int had = a.Result.Tries;
                    Search(a, clock, from + Math.Max(share, until / 50), 1, maxTries, true, cancelled);
                    tries += a.Result.Tries - had;
                    double value = Room(a.Result.Spots) * (a.Reached ? a.Bonus : 1) - 0.01 * a.Result.After.Stray;
                    if (value > bestValue) { best = a; bestValue = value; }
                }
                if (clock.Elapsed.TotalMilliseconds >= until || Stop()) break;
            }
            PackResult result = best!.Result;
            tries -= result.Tries;
            Aim(best.Target);
            _roomFloor = best.Reached && best.Spare == 0 ? 0 : Room(result.Spots);
            if (best.Best == null) { best.Current = null; best.CurrentCost = double.MaxValue; }
            if (!_polish) Search(best, clock, clock.Elapsed.TotalMilliseconds + (budgetMs - clock.Elapsed.TotalMilliseconds) / 2, 2, maxTries, false, cancelled);
            if (_n > 1 && !Stop()) Gather(result, clock, budgetMs, cancelled);
            _roomFloor = 0;
            result.Tries += tries;
            result.Before.Room = Room(start);
            result.After.Room = Room(result.Spots);
            // The old layout may have had more use for its free cells. By type the grouping matters more, and in a container
            // that is at least half empty there is room enough: there the items are gathered at the top in any case.
            int cells = 0;
            for (int y = 0; y < _h; y++) cells += Bits.Count(~_p.Blocked[y] & _full);
            bool scarce = _area.Sum() * 2 > cells;
            if (_mode == PackMode.Compact && scarce && result.Improved && result.After.Room < result.Before.Room)
            { result.Improved = false; result.Spots = start; result.After = result.Before; }
            return result;
        }

        /// <summary>
        /// Places for the free cells, the most useful first: the last cells row by row, or a block in the bottom right corner.
        /// The same number of cells takes more items as a block than as a line one cell high. Large items often leave no way to
        /// get all free cells into the block, so there are smaller blocks too, with a few free cells left over elsewhere.
        /// Pinned items may take the corner. Then the block may also lie between them, anywhere in the container.
        /// </summary>
        private List<Attempt> Targets()
        {
            const int most = 9, mostGaps = 8;
            int free = -_area.Sum();
            for (int y = 0; y < _h; y++) free += Bits.Count(~_p.Blocked[y] & _full);
            var found = new List<Attempt>();
            void Add(ulong[] cells, int spare, double bonus = Tidy)
            {
                if (!found.Any(t => t.Target.SequenceEqual(cells))) found.Add(new Attempt { Target = cells, Spare = spare, Bonus = bonus, Promise = RoomIn(cells) * bonus });
            }
            var line = new ulong[_h];
            for (int y = _h - 1, left = free; y >= 0 && left > 0; y--)
                for (int x = _w - 1; x >= 0 && left > 0; x--)
                    if ((_p.Blocked[y] >> x & 1) == 0) { line[y] |= 1UL << x; left--; }
            Add(line, 0, FullRows);
            for (int tall = 2; tall <= Math.Min(_h, 6); tall++)
            {
                var block = new ulong[_h];
                int left = free;
                for (int x = _w - 1; x >= 0 && left > 0; x--)
                {
                    if (left < free && left < tall) Add((ulong[])block.Clone(), left);   // whole columns only
                    for (int y = _h - 1; y >= _h - tall && left > 0; y--)
                        if ((_p.Blocked[y] >> x & 1) == 0) { block[y] |= 1UL << x; left--; }
                }
                if (left == 0) Add(block, 0);
            }
            List<Attempt> best = found.OrderByDescending(t => t.Promise).ThenBy(t => t.Spare).Take(most).ToList();
            if (!best.Contains(found[0])) best.Add(found[0]);
            if (_p.Blocked.All(row => (row & _full) == 0)) return best;
            // In addition to the places in the corner, not instead of them: many gaps promise much and cannot be reached.
            int corner = found.Count;
            foreach (var (cells, spare) in Gaps(free)) Add(cells, spare);
            best.AddRange(found.Skip(corner).OrderByDescending(t => t.Promise).ThenBy(t => t.Spare).Take(mostGaps));
            return best.OrderByDescending(t => t.Promise).ThenBy(t => t.Spare).ToList();
        }

        /// <summary>The roomiest rectangles between the pinned items, each size at the few spots that are enclosed best.</summary>
        private IEnumerable<(ulong[] cells, int spare)> Gaps(int free)
        {
            const int sizes = 6, spots = 3;
            var found = new List<(int w, int h, int room, List<(int x, int y)> at)>();
            for (int h = 2; h <= Math.Min(_h, 6); h++)
                for (int w = 2; w <= _w && w * h <= free; w++)
                {
                    var at = new List<(int x, int y)>();
                    for (int y = 0; y + h <= _h; y++)
                    {
                        ulong open = _full;
                        for (int r = 0; r < h; r++) open &= ~_p.Blocked[y + r];
                        for (int x = 0; x + w <= _w; x++) if ((open >> x & Bits.Low(w)) == Bits.Low(w)) at.Add((x, y));
                    }
                    if (at.Count == 0) break;   // a wider one has no place either
                    found.Add((w, h, RoomIn(Block(at[0].x, at[0].y, w, h)), at));
                }
            foreach (var (w, h, _, at) in found.OrderByDescending(f => f.room).Take(sizes))
                foreach (var (x, y) in at.OrderByDescending(p => Enclosed(p.x, p.y, w, h)).ThenByDescending(p => p.y).ThenByDescending(p => p.x).Take(spots))
                    yield return (Block(x, y, w, h), free - w * h);
        }

        private ulong[] Block(int x, int y, int w, int h)
        {
            var cells = new ulong[_h];
            for (int r = 0; r < h; r++) cells[y + r] = Bits.Low(w) << x;
            return cells;
        }

        /// <summary>How much of the rectangle's border touches the container's edge or a pinned item.</summary>
        private int Enclosed(int x, int y, int w, int h)
        {
            bool Shut(int cx, int cy) => cx < 0 || cy < 0 || cx >= _w || cy >= _h || (_p.Blocked[cy] >> cx & 1) != 0;
            int sum = 0;
            for (int i = x; i < x + w; i++) sum += (Shut(i, y - 1) ? 1 : 0) + (Shut(i, y + h) ? 1 : 0);
            for (int j = y; j < y + h; j++) sum += (Shut(x - 1, j) ? 1 : 0) + (Shut(x + w, j) ? 1 : 0);
            return sum;
        }

        private void Aim(ulong[] target) => Array.Copy(target, _target, _h);

        private int Room(Spot[] spots) { Measure(spots); return RoomNow(); }

        /// <summary>The room in the layout that was decoded or measured last.</summary>
        private int RoomNow() => RoomIn(_solid.Select(row => ~row & _full).ToArray());

        /// <summary>For every common size: how many cells such items would fill, put one after another into the free cells.</summary>
        private int RoomIn(ulong[] free)
        {
            int sum = 0;
            foreach (var (w, h) in _sizes) sum += w * h * Math.Max(Fit(free, w, h), w == h ? 0 : Fit(free, h, w));
            return sum;
        }

        /// <summary>How many w x h items fit; when no more do, they are turned.</summary>
        private int Fit(ulong[] free, int w, int h)
        {
            var left = (ulong[])free.Clone();
            int count = 0;
            for (int turn = 0; turn < (w == h ? 1 : 2); turn++, (w, h) = (h, w))
                for (int y = 0; y + h <= _h; y++)
                    for (int x = 0; x + w <= _w; x++)
                    {
                        ulong cells = Bits.Low(w) << x;
                        bool fits = true;
                        for (int r = 0; r < h && fits; r++) fits = (left[y + r] & cells) == cells;
                        if (!fits) continue;
                        count++;
                        for (int r = 0; r < h; r++) left[y + r] &= ~cells;
                    }
            return count;
        }

        /// <summary>
        /// Brings alike items together in a finished layout and turns them the same way. Only swaps equal areas: two items with
        /// the same cells, or two rectangles that no item sticks out of, turned or not. So the layout stays as tight as it was.
        /// </summary>
        private void Gather(PackResult result, Stopwatch clock, int budgetMs, Func<bool>? cancelled)
        {
            var now = (Spot[])result.Spots.Clone();
            var owner = new int[_h, _w];
            var moved = new List<(int item, Spot old)>();
            double cost = result.After.Rank, from = clock.Elapsed.TotalMilliseconds, heat = 0;
            int limit = 2000 + 500 * _n;
            Measure(now);
            FillOwners(owner, now);
            for (int tries = 0; tries < limit; tries++)
            {
                if ((tries & 15) == 0)
                {
                    double time = clock.Elapsed.TotalMilliseconds;
                    if (time >= budgetMs || (cancelled != null && cancelled())) return;
                    heat = 0.7 * Math.Pow(0.01, Math.Max((time - from) / Math.Max(1, budgetMs - from), tries / (double)limit));
                }
                moved.Clear();
                int move = Next(100);
                if (!(move < 25 ? SwapItems(now, moved) : move < 85 || !_canTurn ? SwapAreas(now, owner, moved) : TurnAreas(now, owner, moved))) continue;
                foreach (var (item, old) in moved) Lift(item, old);
                foreach (var (item, _) in moved) Put(item, now[item]);
                Stats s = RateMoved(now, moved);
                result.Tries++;
                if (s.Rank <= cost || NextDouble() < Math.Exp((cost - s.Rank) / heat))
                {
                    cost = s.Rank;
                    foreach (var (item, old) in moved) Own(owner, item, old, false);
                    foreach (var (item, _) in moved) Own(owner, item, now[item], true);
                    if (s.Rank < result.After.Rank - 1e-9 && (_roomFloor == 0 || RoomNow() >= _roomFloor))
                    { CountTypeBlocks(ref s, now); result.After = s; result.Spots = (Spot[])now.Clone(); result.Improved = true; }
                }
                else
                {
                    foreach (var (item, _) in moved) Lift(item, now[item]);
                    foreach (var (item, old) in moved) { now[item] = old; Put(item, old); }
                    RateGroups(now, moved);
                }
            }
        }

        private void FillOwners(int[,] owner, Spot[] spots)
        {
            for (int y = 0; y < _h; y++) for (int x = 0; x < _w; x++) owner[y, x] = (_p.Blocked[y] >> x & 1) != 0 ? -2 : -1;
            for (int i = 0; i < _n; i++) Own(owner, i, spots[i], true);
        }

        /// <summary>Writes the item into the cells of the spot, or takes it out again.</summary>
        private void Own(int[,] owner, int item, Spot spot, bool there)
        {
            Pose pose = _p.Items[item].Poses[spot.Pose];
            for (int y = spot.Y; y < spot.Y + pose.Height; y++)
                for (ulong m = pose.Rows[y - spot.Y] << spot.X; m != 0; m &= m - 1)
                {
                    int x = Bits.Lowest(m);
                    owner[y, x] = there ? item : (_p.Blocked[y] >> x & 1) != 0 ? -2 : -1;
                }
        }

        private int PoseLike(int item, Pose wanted)
        {
            Pose[] poses = _p.Items[item].Poses;
            for (int k = 0; k < poses.Length; k++) if (poses[k].SameCells(wanted)) return k;
            return -1;
        }

        private bool SwapItems(Spot[] now, List<(int item, Spot old)> moved)
        {
            int a = Next(_n), first = Next(_n);
            Pose cells = _p.Items[a].Poses[now[a].Pose];
            for (int k = 0; k < _n; k++)
            {
                int b = (first + k) % _n;
                if (_id[a] == _id[b] || _area[a] != _area[b]) continue;
                int poseA = PoseLike(a, _p.Items[b].Poses[now[b].Pose]), poseB = PoseLike(b, cells);
                if (poseA < 0 || poseB < 0) continue;
                Spot oldA = now[a], oldB = now[b];
                moved.Add((a, oldA)); moved.Add((b, oldB));
                now[a] = new Spot(poseA, oldB.X, oldB.Y);
                now[b] = new Spot(poseB, oldA.X, oldA.Y);
                return true;
            }
            return false;
        }

        private bool SwapAreas(Spot[] now, int[,] owner, List<(int item, Spot old)> moved)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                int a = Next(_n);
                Pose pose = _p.Items[a].Poses[now[a].Pose];
                int w = pose.Width + (Next(2) == 0 ? 0 : Next(5)), h = pose.Height + (Next(2) == 0 ? 0 : Next(4));
                if (w > _w || h > _h) continue;
                int x1 = now[a].X, y1 = now[a].Y, x2 = Next(_w - w + 1), y2 = Next(_h - h + 1);
                if (Math.Abs(x1 - x2) < w && Math.Abs(y1 - y2) < h) continue;
                if (!Whole(owner, x1, y1, w, h) || !Whole(owner, x2, y2, w, h)) continue;
                if (Take(now, owner, x1, y1, w, h, moved) && Take(now, owner, x2, y2, w, h, moved))
                {
                    foreach (var (item, old) in moved)
                    {
                        bool inFirst = old.X >= x1 && old.X < x1 + w && old.Y >= y1 && old.Y < y1 + h;
                        now[item] = inFirst ? new Spot(old.Pose, old.X + x2 - x1, old.Y + y2 - y1) : new Spot(old.Pose, old.X + x1 - x2, old.Y + y1 - y2);
                    }
                    return true;
                }
                moved.Clear();
            }
            return false;
        }

        /// <summary>Turns a square area with everything in it, or swaps two areas and turns both.</summary>
        private bool TurnAreas(Spot[] now, int[,] owner, List<(int item, Spot old)> moved)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                int a = Next(_n);
                if (_p.Items[a].Poses.Length < 2) continue;
                Pose pose = _p.Items[a].Poses[now[a].Pose];
                bool square = Next(2) == 0;
                int w = pose.Width + (Next(2) == 0 ? 0 : Next(5)), h = pose.Height + (Next(2) == 0 ? 0 : Next(4));
                if (square) w = h = Math.Max(pose.Width, pose.Height) + (Next(3) == 0 ? Next(4) : 0);
                if (w > _w || h > _h || h > _w || w > _h) continue;
                int x1 = now[a].X, y1 = now[a].Y, x2, y2;
                if (square)
                {
                    x1 -= Next(w - pose.Width + 1); y1 -= Next(h - pose.Height + 1);
                    if (x1 < 0 || y1 < 0) continue;
                    x2 = x1; y2 = y1;
                }
                else
                {
                    x2 = Next(_w - h + 1); y2 = Next(_h - w + 1);
                    if (x1 < x2 + h && x2 < x1 + w && y1 < y2 + w && y2 < y1 + h) continue;   // they overlap
                }
                if (!Whole(owner, x1, y1, w, h) || (!square && !Whole(owner, x2, y2, h, w))) continue;
                if (Take(now, owner, x1, y1, w, h, moved) && (square || Take(now, owner, x2, y2, h, w, moved)))
                {
                    bool can = true;
                    foreach (var (item, old) in moved) can &= _turned[item][old.Pose] >= 0;
                    if (can)
                    {
                        foreach (var (item, old) in moved)
                        {
                            bool inFirst = square || (old.X >= x1 && old.X < x1 + w && old.Y >= y1 && old.Y < y1 + h);
                            int tall = _p.Items[item].Poses[old.Pose].Height, pose2 = _turned[item][old.Pose];
                            now[item] = inFirst ? new Spot(pose2, x2 + h - (old.Y - y1) - tall, y2 + old.X - x1) : new Spot(pose2, x1 + w - (old.Y - y2) - tall, y1 + old.X - x2);
                        }
                        return true;
                    }
                }
                moved.Clear();
            }
            return false;
        }

        /// <summary>True when the rectangle is inside the container and no item crosses its border.</summary>
        private bool Whole(int[,] owner, int x, int y, int w, int h)
        {
            if (x + w > _w || y + h > _h) return false;
            for (int i = x; i < x + w; i++)
            {
                if (y > 0 && owner[y, i] >= 0 && owner[y, i] == owner[y - 1, i]) return false;
                if (y + h < _h && owner[y + h - 1, i] >= 0 && owner[y + h - 1, i] == owner[y + h, i]) return false;
            }
            for (int j = y; j < y + h; j++)
            {
                if (x > 0 && owner[j, x] >= 0 && owner[j, x] == owner[j, x - 1]) return false;
                if (x + w < _w && owner[j, x + w - 1] >= 0 && owner[j, x + w - 1] == owner[j, x + w]) return false;
            }
            return true;
        }

        private bool Take(Spot[] now, int[,] owner, int x, int y, int w, int h, List<(int item, Spot old)> moved)
        {
            for (int j = y; j < y + h; j++)
                for (int i = x; i < x + w; i++)
                {
                    int item = owner[j, i];
                    if (item == -2) return false;
                    if (item < 0) continue;
                    bool known = false;
                    foreach (var m in moved) if (m.item == item) { known = true; break; }
                    if (known) continue;
                    Spot spot = now[item];
                    Pose pose = _p.Items[item].Poses[spot.Pose];
                    if (spot.X < x || spot.Y < y || spot.X + pose.Width > x + w || spot.Y + pose.Height > y + h) return false;
                    moved.Add((item, spot));
                }
            return true;
        }

        private void Search(Attempt a, Stopwatch clock, double until, int passes, int maxTries, bool stopWhenTidy, Func<bool>? cancelled)
        {
            PackResult result = a.Result;
            if (_n == 0 || (stopWhenTidy && a.Reached)) return;

            Stats Try(Plan plan, Plan? from)
            {
                result.Tries++;
                if (!Decode(plan, from)) return plan.Stats;   // the same layout again
                Stats s = plan.Stats;
                if (s.Complete && s.Rank < result.After.Rank - 1e-9 && (_roomFloor == 0 || RoomNow() >= _roomFloor))
                {
                    CountTypeBlocks(ref s, plan.Spots);
                    result.After = s; result.Spots = (Spot[])plan.Spots.Clone(); result.Improved = true;
                    Drop(a.Best, a.Current); a.Best = plan;
                }
                return s;
            }

            if (a.Current == null)
                foreach (Plan plan in Seeds())
                {
                    Stats s = Try(plan, null);
                    if (s.Cost < a.CurrentCost) { a.Current = plan; a.CurrentCost = s.Cost; }
                    if ((stopWhenTidy && a.Reached) || clock.Elapsed.TotalMilliseconds >= until) return;
                }

            // Several passes, each cooling down from the best plan known so far. Small containers run out of tries, big ones of time.
            int perPass = Math.Min(maxTries / passes, 750 + 250 * _n);
            double hot = _mode == PackMode.Compact ? 1.5 : 2.5, begin = clock.Elapsed.TotalMilliseconds;
            for (int pass = 0; pass < passes; pass++)
            {
                if (a.Best != null) { a.Current = Copy(a.Best); a.CurrentCost = result.After.Cost; }
                double from = clock.Elapsed.TotalMilliseconds, to = begin + (until - begin) * (pass + 1) / passes, heat = hot;
                for (int tries = 0; tries < perPass; tries++)
                {
                    if ((tries & 15) == 0)
                    {
                        double now = clock.Elapsed.TotalMilliseconds;
                        if (now >= to) break;
                        if (cancelled != null && cancelled()) return;
                        heat = hot * Math.Pow(0.02, Math.Max((now - from) / (to - from), tries / (double)perPass));
                    }
                    Plan next = Mutate(a.Current!);
                    Stats s = Try(next, a.Current);
                    if (stopWhenTidy && a.Reached) return;
                    if (s.Cost <= a.CurrentCost || NextDouble() < Math.Exp((a.CurrentCost - s.Cost) / heat)) { Drop(a.Current, a.Best); a.Current = next; a.CurrentCost = s.Cost; }
                    else Drop(next, a.Best);
                }
            }
        }

        // Plans are used again: thousands of new ones a second would keep the game's garbage collector busy.
        private Plan Copy(Plan from)
        {
            Plan p = _spare.Count > 0 ? _spare.Pop() : new Plan(_n);
            p.CopyFrom(from);
            return p;
        }

        private void Drop(Plan? plan, Plan? inUse) { if (plan != null && plan != inUse) _spare.Push(plan); }

        private IEnumerable<Plan> Seeds()
        {
            int[] all = Enumerable.Range(0, _n).ToArray();
            int Long(int i) => Math.Max(_p.Items[i].Poses[0].Width, _p.Items[i].Poses[0].Height);
            var typeArea = new int[_byType.Count];
            for (int i = 0; i < _n; i++) typeArea[_type[i]] += _area[i];
            var orders = new List<int[]>
            {
                all.OrderByDescending(i => typeArea[_type[i]]).ThenBy(i => _type[i]).ThenByDescending(i => _area[i]).ThenBy(i => _id[i]).ToArray(),
                all.OrderByDescending(i => typeArea[_type[i]]).ThenBy(i => _type[i]).ThenByDescending(Long).ThenBy(i => _id[i]).ToArray(),
                all.OrderByDescending(i => _area[i]).ThenBy(i => _id[i]).ToArray(),
                all.OrderByDescending(Long).ThenByDescending(i => _area[i]).ThenBy(i => _id[i]).ToArray(),
                all.OrderBy(i => _p.Items[i].Start.Y).ThenBy(i => _p.Items[i].Start.X).ToArray(),
            };
            foreach (int[] order in orders)
                foreach (double touch in new[] { 0.3, 0.05, 1.0 })
                {
                    var plan = new Plan(_n) { Touch = touch, Kin = _mode == PackMode.ByType ? 0.8 : 0.1 };
                    order.CopyTo(plan.Order, 0);
                    Array.Fill(plan.Pose, -1);
                    yield return plan;
                }
        }

        private Plan Mutate(Plan from)
        {
            Plan p = Copy(from);
            int[] o = p.Order;
            int kind = Next(100);
            if (kind < 35) { int a = Next(_n), b = Next(_n); (o[a], o[b]) = (o[b], o[a]); }
            else if (kind < 70) Move(o, Next(_n), Next(_n));
            else if (kind < 80)
            {   // bring an item next to another one of its type
                int a = Next(_n), t = _type[o[a]], b = Next(_n);
                for (int k = 0; k < _n; k++) { int c = (b + k) % _n; if (c != a && _type[o[c]] == t) { Move(o, a, c); break; } }
            }
            else if (kind < 88) { int i = Next(_n); p.Pose[i] = Next(_p.Items[i].Poses.Length + 1) - 1; }
            else if (kind < 94)
            {   // a whole type goes to another place in the order
                int t = _type[Next(_n)];
                int group = 0;
                foreach (int i in o) if (_type[i] == t) group++;
                int at = Next(_n - group + 1), rest = 0, next = at;
                foreach (int i in from.Order)
                    if (_type[i] == t) o[next++] = i;
                    else { o[rest < at ? rest : rest + group] = i; rest++; }
            }
            else if (kind < 97) p.Touch = NextDouble() * 1.5;
            else p.Kin = NextDouble() * (_mode == PackMode.ByType ? 2.5 : 0.5);
            return p;
        }

        private static void Move(int[] o, int from, int to)
        {
            int v = o[from];
            if (from < to) Array.Copy(o, from + 1, o, from, to - from); else Array.Copy(o, to, o, to + 1, from - to);
            o[to] = v;
        }

        private void Clear()
        {
            // The cells beyond the right edge count as taken.
            for (int y = 0; y < _h; y++) { _solid[y] = _p.Blocked[y] | ~_full; _occ[y] = _solid[y] | _target[y]; }
            _byType.Clear(); _byId.Clear();
            Array.Clear(_lying, 0, _lying.Length); Array.Clear(_standing, 0, _standing.Length);
        }

        private void CountWay(int item, int pose, int by)
        {
            Pose[] poses = _p.Items[item].Poses;
            if (poses.Length < 2 || poses[pose].Width == poses[pose].Height) return;
            if (poses[pose].Width > poses[pose].Height) _lying[_id[item]] += by; else _standing[_id[item]] += by;
        }

        private void Put(int item, Spot spot)
        {
            Pose pose = _p.Items[item].Poses[spot.Pose];
            int type = _type[item], id = _id[item], t = type * _h + spot.Y, d = id * _h + spot.Y;
            _byType.Placed[type]++; _byId.Placed[id]++; CountWay(item, spot.Pose, 1);
            for (int r = 0; r < pose.Height; r++)
            {
                ulong m = pose.Rows[r] << spot.X;
                _occ[spot.Y + r] |= m; _solid[spot.Y + r] |= m; _byType.Rows[t + r] |= m; _byId.Rows[d + r] |= m;
            }
        }

        /// <summary>Takes an item out again. The board used for placing items is not kept up to date.</summary>
        private void Lift(int item, Spot spot)
        {
            Pose pose = _p.Items[item].Poses[spot.Pose];
            int type = _type[item], id = _id[item], t = type * _h + spot.Y, d = id * _h + spot.Y;
            _byType.Placed[type]--; _byId.Placed[id]--; CountWay(item, spot.Pose, -1);
            for (int r = 0; r < pose.Height; r++)
            {
                ulong m = ~(pose.Rows[r] << spot.X);
                _solid[spot.Y + r] = (_solid[spot.Y + r] & m) | _p.Blocked[spot.Y + r]; _byType.Rows[t + r] &= m; _byId.Rows[d + r] &= m;
            }
        }

        /// <summary>
        /// Lays the items down in the plan's order. Up to the first difference from the plan it was made from, they go where
        /// they went then. False when there is no difference at all.
        /// </summary>
        private bool Decode(Plan plan, Plan? from)
        {
            int[] order = plan.Order;
            Spot[] spots = plan.Spots;
            int same = 0;
            if (from != null && plan.Touch == from.Touch && plan.Kin == from.Kin)
                for (; same < _n; same++)
                {
                    int i = order[same], was = from.Order[same];
                    if (i != was && _kind[i] != _kind[was] || plan.Pose[i] != from.Pose[was]) break;
                    spots[i] = from.Spots[was];
                }
            if (same == _n) return false;

            Clear();
            int missing = 0;
            for (int k = 0; k < _n; k++)
            {
                int i = order[k];
                if (k >= same) spots[i] = Place(i, plan);
                if (spots[i].Pose < 0) missing += _area[i]; else Put(i, spots[i]);
            }
            plan.Stats = Rate(spots, missing);
            return true;
        }

        /// <summary>The best free spot for the item, with pose -1 when there is none.</summary>
        private Spot Place(int item, Plan plan)
        {
            Pose[] poses = _p.Items[item].Poses;
            int kinType = _type[item] * _h, kinId = _id[item] * _h, only = plan.Pose[item];
            bool kin = _byType.Placed[_type[item]] > 0 || _byId.Placed[_id[item]] > 0;
            // What a taken cell next to the item is worth at most. The margin makes up for rounding.
            double most = kin ? plan.Touch + 1.5 * plan.Kin : plan.Touch;
            const double margin = 1e-9;
            double bestCost = double.MaxValue;
            var spot = new Spot(-1, 0, 0);
            // An item that finds no room beside the place kept free may use that place too.
            for (int round = 0; round < 2 && spot.Pose < 0; round++)
            {
                ulong[] taken = round == 0 ? _occ : _solid;
                for (int k = 0; k < poses.Length; k++)
                {
                    if (only >= 0 && only != k) continue;
                    Pose pose = poses[k];
                    if (pose.Width > _w) continue;
                    int height = pose.Height, known = 0;
                    double bonus = pose.RimCells * most, across = 0;
                    if (poses.Length > 1 && pose.Width != pose.Height)
                    {
                        int same = _lying[_id[item]], other = _standing[_id[item]];
                        if (pose.Width > pose.Height ? other > same : same > other) across = 1;
                    }
                    ulong columns = Bits.Low(_w - pose.Width + 1);
                    for (int y = 0; y + height <= _h; y++)
                    {
                        double basic = (y + height) * 2.0 + y * 0.5 + across;
                        if (basic - bonus >= bestCost + margin) break;
                        ulong free = columns;
                        if (pose.IsRectangle)
                        {
                            for (; known < y + height; known++) _fits[known] = Bits.Runs(~taken[known], pose.Width);
                            for (int r = y; r < y + height && free != 0; r++) free &= _fits[r];
                        }
                        else
                            for (int r = 0; r < height && free != 0; r++)
                                for (ulong cells = pose.Rows[r], o = taken[y + r]; cells != 0; cells &= cells - 1) free &= ~(o >> Bits.Lowest(cells));
                        // Only the ends of each free stretch: a spot in the middle touches nothing on its sides.
                        for (ulong ends = free & (~(free << 1) | ~(free >> 1)); ends != 0; ends &= ends - 1)
                        {
                            int x = Bits.Lowest(ends);
                            int touch = Around(taken, 0, pose, x, y) + (y == 0 ? pose.Above : 0) + (x == 0 ? pose.LeftOf : 0);
                            double cost = basic + x * 0.001 - touch * plan.Touch;
                            if (kin)
                            {
                                if (basic + x * 0.001 - touch * most >= bestCost + margin) continue;
                                cost -= (Around(_byType.Rows, kinType, pose, x, y) + 0.5 * Around(_byId.Rows, kinId, pose, x, y)) * plan.Kin;
                            }
                            if (cost < bestCost) { bestCost = cost; spot = new Spot(k, x, y); }
                        }
                    }
                }
            }
            return spot;
        }

        /// <summary>How many cells around the item are set on the board that begins at the given row.</summary>
        private int Around(ulong[] board, int at, Pose pose, int x, int y)
        {
            int height = pose.Height, sum = 0;
            at += y;
            if (pose.IsRectangle)
            {
                ulong line = pose.Rows[0] << x;
                int right = x + pose.Width;
                if (y > 0) { ulong m = board[at - 1] & line; if (m != 0) sum = Bits.Count(m); }
                if (y + height < _h) { ulong m = board[at + height] & line; if (m != 0) sum += Bits.Count(m); }
                ulong sides = 0;
                if (x > 0) for (int r = at; r < at + height; r++) sides += (board[r] >> (x - 1) & 1) + (board[r] >> right & 1);
                else for (int r = at; r < at + height; r++) sides += board[r] >> right & 1;
                return sum + (int)sides;
            }
            ulong[] rim = x == 0 ? pose.RimAtEdge : pose.Rim;
            int shift = x == 0 ? 0 : x - 1;
            for (int r = y > 0 ? -1 : 0, end = Math.Min(height, _h - 1 - y); r <= end; r++)
            {
                ulong m = board[at + r] & (rim[r + 1] << shift);
                if (m != 0) sum += Bits.Count(m);
            }
            return sum;
        }

        /// <summary>Rates a finished layout, for example the one the player has now.</summary>
        public Stats Measure(Spot[] spots)
        {
            Clear();
            for (int i = 0; i < _n; i++) Put(i, spots[i]);
            Stats s = Rate(spots, 0);
            CountTypeBlocks(ref s, spots);
            return s;
        }

        private Stats Rate(Spot[] spots, int missing)
        {
            if (_mode == PackMode.ByType) for (int t = 0; t < _byType.Count; t++) _byType.Rate(t, true, _p.Items, spots, _left, _fill);
            for (int d = 0; d < _byId.Count; d++) _byId.Rate(d, true, _p.Items, spots, _left, _fill);
            return Sum(spots, missing);
        }

        /// <summary>The same after a few items have moved: the other groups are as they were.</summary>
        private Stats RateMoved(Spot[] spots, List<(int item, Spot old)> moved)
        {
            RateGroups(spots, moved);
            return Sum(spots, 0);
        }

        private void RateGroups(Spot[] spots, List<(int item, Spot old)> moved)
        {
            for (int m = 0; m < moved.Count; m++)
            {
                int type = _type[moved[m].item], id = _id[moved[m].item];
                bool typeDone = _mode == PackMode.Compact, idDone = false;
                for (int k = 0; k < m; k++) { typeDone |= _type[moved[k].item] == type; idDone |= _id[moved[k].item] == id; }
                if (!typeDone) _byType.Rate(type, true, _p.Items, spots, _left, _fill);
                if (!idDone) _byId.Rate(id, true, _p.Items, spots, _left, _fill);
            }
        }

        private Stats Sum(Spot[] spots, int missing)
        {
            var s = new Stats { Complete = missing == 0 };
            for (int i = 0; i < _n; i++) if (spots[i].Pose >= 0) s.Rows = Math.Max(s.Rows, spots[i].Y + _p.Items[i].Poses[spots[i].Pose].Height);
            s.LargestFree = LargestFree();
            CountStray(ref s);
            int typePairs = 0, idPairs = 0;
            if (_mode == PackMode.ByType) for (int t = 0; t < _byType.Count; t++) { s.TypeBlocks += _byType.Pieces[t]; typePairs += _byType.Pairs[t]; }
            for (int d = 0; d < _byId.Count; d++) { s.IdBlocks += _byId.Pieces[d]; idPairs += _byId.Pairs[d]; }
            // First of all no holes: the free cells are all in the place kept for them. Types and names come after that.
            s.Cost = s.Stray * 4.0 + s.StrayRows * 1.0 + s.Rows * 0.5 * _w - s.LargestFree * 0.1;
            s.Cost += _mode == PackMode.Compact
                ? s.IdBlocks * 0.6 - idPairs * 0.05
                : s.TypeBlocks * 6.0 + s.IdBlocks * 1.5 - typePairs * 0.1 - idPairs * 0.1;
            for (int d = 0; d < _lying.Length; d++) s.Across += Math.Min(_lying[d], _standing[d]);
            s.Cost += s.Across * (_mode == PackMode.Compact ? 1.0 : 2.0) + missing * 1000.0;
            s.Rank = s.Cost + s.Stray * 1000.0;
            return s;
        }

        /// <summary>The compact mode does not search by types, so it counts them only for layouts it keeps.</summary>
        private void CountTypeBlocks(ref Stats s, Spot[] spots)
        {
            if (_mode == PackMode.ByType) return;
            s.TypeBlocks = 0;
            for (int t = 0; t < _byType.Count; t++) { _byType.Rate(t, false, _p.Items, spots, _left, _fill); s.TypeBlocks += _byType.Pieces[t]; }
        }

        private void CountStray(ref Stats s)
        {
            for (int y = 0; y < _h; y++)
            {
                int stray = Bits.Count(~(_solid[y] | _target[y]) & _full);
                s.Stray += stray;
                s.StrayRows += stray * (_h - 1 - y);
            }
        }

        /// <summary>The largest free rectangle, in cells.</summary>
        private int LargestFree()
        {
            int best = 0;
            for (int bottom = 0; bottom < _h; bottom++)
            {
                ulong open = ~_solid[bottom];
                for (int top = bottom; open != 0; open &= ~_solid[top])
                {
                    int tall = bottom - top + 1, wide = best / tall + 1;   // only a wider one is of interest
                    for (ulong runs = wide <= _w ? Bits.Runs(open, wide) : 0; runs != 0; runs &= open >> (wide++)) best = tall * wide;
                    if (--top < 0) break;
                }
            }
            return best;
        }
    }
}
