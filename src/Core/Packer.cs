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

        public Pose(int orientation, ulong[] rows)
        {
            Orientation = orientation;
            Rows = rows;
            Height = rows.Length;
            ulong all = 0;
            foreach (ulong row in rows) { all |= row; Area += Bits.Count(row); }
            while (all != 0) { Width++; all >>= 1; }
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
        /// <summary>Free cells that are not at the very end (the last cells, read row by row), and how many rows too high they are.</summary>
        public int Stray, StrayRows;
        /// <summary>Cost guides the search, which may pass through layouts with holes. Rank picks the result: fewest holes first.</summary>
        public double Cost, Rank;
        public override string ToString() => $"rows={Rows} holes={Stray} largestFree={LargestFree} typeBlocks={TypeBlocks} idBlocks={IdBlocks}";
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
        private readonly int _w, _h, _n, _types, _ids;
        private readonly int[] _type, _id, _area;
        private readonly ulong _full;
        private readonly ulong[] _occ;
        private readonly ulong[][] _typeOcc, _idOcc;
        private readonly ulong[] _left, _fill;
        private readonly int[] _heights, _stack;
        private uint _seed = 2463534242;

        private sealed class Plan
        {
            public int[] Order = Array.Empty<int>();
            public int[] Pose = Array.Empty<int>();   // -1: any
            public double Touch, Kin;
            public Plan Clone() => new Plan { Order = (int[])Order.Clone(), Pose = (int[])Pose.Clone(), Touch = Touch, Kin = Kin };
        }

        public Packer(PackProblem problem, PackMode mode)
        {
            if (problem.Width < 1 || problem.Width > MaxWidth || problem.Height < 1) throw new ArgumentException("Unsupported container size.");
            _p = problem; _mode = mode;
            _w = problem.Width; _h = problem.Height; _n = problem.Items.Length;
            _full = Bits.Low(_w);
            _type = Number(problem.Items.Select(i => i.Type), out _types);
            _id = Number(problem.Items.Select(i => i.Id), out _ids);
            _area = problem.Items.Select(i => i.Poses[0].Area).ToArray();
            _occ = new ulong[_h];
            _typeOcc = Boards(_types); _idOcc = Boards(_ids);
            _left = new ulong[_h]; _fill = new ulong[_h];
            _heights = new int[_w + 1]; _stack = new int[_w + 2];
        }

        private ulong[][] Boards(int n) { var b = new ulong[n][]; for (int i = 0; i < n; i++) b[i] = new ulong[_h]; return b; }

        private static int[] Number(IEnumerable<string> keys, out int count)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var result = keys.Select(k => { if (!seen.TryGetValue(k, out int v)) seen[k] = v = seen.Count; return v; }).ToArray();
            count = seen.Count;
            return result;
        }

        private int Next(int n) { _seed ^= _seed << 13; _seed ^= _seed >> 17; _seed ^= _seed << 5; return (int)(_seed % (uint)n); }
        private double NextDouble() => Next(1 << 24) / (double)(1 << 24);

        public PackResult Solve(int budgetMs, int maxTries = int.MaxValue, Func<bool>? cancelled = null)
        {
            var clock = Stopwatch.StartNew();
            PackResult result = Search(budgetMs * 6 / 10, maxTries, cancelled);
            if (_n > 1 && (cancelled == null || !cancelled())) Gather(result, clock, budgetMs, cancelled);
            return result;
        }

        /// <summary>
        /// Brings alike items together in a finished layout. Only swaps equal areas: two items with the same cells, or two
        /// rectangles that no item sticks out of. So the layout stays as tight as it was.
        /// </summary>
        private void Gather(PackResult result, Stopwatch clock, int budgetMs, Func<bool>? cancelled)
        {
            var now = (Spot[])result.Spots.Clone();
            var owner = new int[_h, _w];
            var moved = new List<(int item, Spot old)>();
            double cost = result.After.Rank, from = clock.Elapsed.TotalMilliseconds, heat = 0;
            int limit = 4000 + 1000 * _n;
            FillOwners(owner, now);
            for (int tries = 0; tries < limit; tries++)
            {
                if ((tries & 15) == 0)
                {
                    double time = clock.Elapsed.TotalMilliseconds;
                    if (time >= budgetMs || (cancelled != null && cancelled())) return;
                    heat = 5 * Math.Pow(0.01, Math.Max((time - from) / Math.Max(1, budgetMs - from), tries / (double)limit));
                }
                moved.Clear();
                if (!(Next(100) < 40 ? SwapItems(now, moved) : SwapAreas(now, owner, moved))) continue;
                Stats s = Measure(now);
                result.Tries++;
                if (s.Rank <= cost || NextDouble() < Math.Exp((cost - s.Rank) / heat))
                {
                    cost = s.Rank;
                    FillOwners(owner, now);
                    if (s.Rank < result.After.Rank - 1e-9) { result.After = s; result.Spots = (Spot[])now.Clone(); result.Improved = true; }
                }
                else foreach (var (item, old) in moved) now[item] = old;
            }
        }

        private void FillOwners(int[,] owner, Spot[] spots)
        {
            for (int y = 0; y < _h; y++) for (int x = 0; x < _w; x++) owner[y, x] = (_p.Blocked[y] >> x & 1) != 0 ? -2 : -1;
            for (int i = 0; i < _n; i++)
            {
                Pose pose = _p.Items[i].Poses[spots[i].Pose];
                for (int y = 0; y < pose.Height; y++)
                    for (ulong m = pose.Rows[y]; m != 0; m &= m - 1) owner[spots[i].Y + y, spots[i].X + Bits.Lowest(m)] = i;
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

        private PackResult Search(int budgetMs, int maxTries, Func<bool>? cancelled)
        {
            var start = _p.Items.Select(i => i.Start).ToArray();
            Stats before = Measure(start);
            var result = new PackResult { Spots = start, Before = before, After = before };
            if (_n == 0) return result;

            var clock = Stopwatch.StartNew();
            var spots = new Spot[_n];
            Plan? best = null, current = null;
            double currentCost = double.MaxValue;
            foreach (Plan plan in Seeds())
            {
                Stats s = Decode(plan, spots);
                result.Tries++;
                if (s.Cost < currentCost) { current = plan; currentCost = s.Cost; }
                if (s.Complete && s.Rank < result.After.Rank - 1e-9) { result.After = s; result.Spots = (Spot[])spots.Clone(); result.Improved = true; best = plan; }
                if (clock.ElapsedMilliseconds >= budgetMs) return result;
            }

            // Several passes, each cooling down from the best plan known so far. Small containers run out of tries, big ones of time.
            const int passes = 4;
            int perPass = Math.Min(maxTries / passes, 1500 + 500 * _n);
            double hot = _mode == PackMode.Compact ? 10 : 14;
            for (int pass = 0; pass < passes; pass++)
            {
                if (best != null) { current = best.Clone(); currentCost = result.After.Cost; }
                double from = clock.Elapsed.TotalMilliseconds, to = budgetMs * (double)(pass + 1) / passes, heat = hot;
                for (int tries = 0; tries < perPass; tries++)
                {
                    if ((tries & 15) == 0)
                    {
                        double now = clock.Elapsed.TotalMilliseconds;
                        if (now >= to) break;
                        if (cancelled != null && cancelled()) return result;
                        heat = hot * Math.Pow(0.02, Math.Max((now - from) / (to - from), tries / (double)perPass));
                    }
                    Plan next = Mutate(current!);
                    Stats s = Decode(next, spots);
                    result.Tries++;
                    if (s.Complete && s.Rank < result.After.Rank - 1e-9)
                    { result.After = s; result.Spots = (Spot[])spots.Clone(); result.Improved = true; best = next; }
                    if (s.Cost <= currentCost || NextDouble() < Math.Exp((currentCost - s.Cost) / heat)) { current = next; currentCost = s.Cost; }
                }
            }
            return result;
        }

        private IEnumerable<Plan> Seeds()
        {
            int[] any = Enumerable.Repeat(-1, _n).ToArray();
            int[] all = Enumerable.Range(0, _n).ToArray();
            int Long(int i) => Math.Max(_p.Items[i].Poses[0].Width, _p.Items[i].Poses[0].Height);
            var typeArea = new int[_types];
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
                    yield return new Plan { Order = order, Pose = any, Touch = touch, Kin = _mode == PackMode.ByType ? 0.8 : 0.1 };
        }

        private Plan Mutate(Plan from)
        {
            Plan p = from.Clone();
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
                int[] group = o.Where(i => _type[i] == t).ToArray(), rest = o.Where(i => _type[i] != t).ToArray();
                int at = Next(rest.Length + 1);
                p.Order = rest.Take(at).Concat(group).Concat(rest.Skip(at)).ToArray();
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
            Array.Copy(_p.Blocked, _occ, _h);
            foreach (ulong[] b in _typeOcc) Array.Clear(b, 0, _h);
            foreach (ulong[] b in _idOcc) Array.Clear(b, 0, _h);
        }

        private void Put(int item, Pose pose, int x, int y)
        {
            ulong[] t = _typeOcc[_type[item]], d = _idOcc[_id[item]];
            for (int r = 0; r < pose.Height; r++) { ulong m = pose.Rows[r] << x; _occ[y + r] |= m; t[y + r] |= m; d[y + r] |= m; }
        }

        private Stats Decode(Plan plan, Spot[] spots)
        {
            Clear();
            int missing = 0;
            foreach (int i in plan.Order)
            {
                Pose[] poses = _p.Items[i].Poses;
                ulong[] kinType = _typeOcc[_type[i]], kinId = _idOcc[_id[i]];
                double bestCost = double.MaxValue;
                Spot spot = default;
                int only = plan.Pose[i];
                for (int k = 0; k < poses.Length; k++)
                {
                    if (only >= 0 && only != k) continue;
                    Pose pose = poses[k];
                    int edge = 2 * (pose.Width + pose.Height);
                    double bonus = edge * (plan.Touch + 1.5 * plan.Kin);
                    ulong columns = Bits.Low(_w - pose.Width + 1);
                    if (pose.Width > _w) continue;
                    for (int y = 0; y + pose.Height <= _h; y++)
                    {
                        double basic = (y + pose.Height) * 2.0 + y * 0.5;
                        if (basic - bonus >= bestCost) break;
                        ulong free = columns;
                        for (int r = 0; r < pose.Height && free != 0; r++)
                        {
                            ulong cells = pose.Rows[r], o = _occ[y + r];
                            while (cells != 0) { free &= ~(o >> Bits.Lowest(cells)); cells &= cells - 1; }
                        }
                        // Only the ends of each free stretch: a spot in the middle touches nothing on its sides.
                        ulong ends = free & (~(free << 1) | ~(free >> 1));
                        while (ends != 0)
                        {
                            int x = Bits.Lowest(ends);
                            ends &= ends - 1;
                            int touch = 0, sameType = 0, sameId = 0;
                            for (int r = -1; r <= pose.Height; r++)
                            {
                                ulong mid = r >= 0 && r < pose.Height ? pose.Rows[r] << x : 0;
                                ulong up = r + 1 < pose.Height ? pose.Rows[r + 1] << x : 0;
                                ulong down = r > 0 ? pose.Rows[r - 1] << x : 0;
                                ulong rim = ((mid << 1) | (mid >> 1) | up | down) & ~mid;
                                int yy = y + r;
                                if (yy < 0) { touch += Bits.Count(rim); continue; }
                                if (yy >= _h) continue;
                                if (x == 0 && (mid & 1) != 0) touch++;
                                touch += Bits.Count(rim & (_occ[yy] | ~_full));
                                sameType += Bits.Count(rim & kinType[yy]);
                                sameId += Bits.Count(rim & kinId[yy]);
                            }
                            double cost = basic + x * 0.001 - touch * plan.Touch - (sameType + 0.5 * sameId) * plan.Kin;
                            if (cost < bestCost) { bestCost = cost; spot = new Spot(k, x, y); }
                        }
                    }
                }
                if (bestCost == double.MaxValue) { missing += _area[i]; spots[i] = new Spot(-1, 0, 0); continue; }
                spots[i] = spot;
                Put(i, poses[spot.Pose], spot.X, spot.Y);
            }
            return Rate(spots, missing);
        }

        /// <summary>Rates a finished layout, for example the one the player has now.</summary>
        public Stats Measure(Spot[] spots)
        {
            Clear();
            for (int i = 0; i < _n; i++) Put(i, _p.Items[i].Poses[spots[i].Pose], spots[i].X, spots[i].Y);
            return Rate(spots, 0);
        }

        private Stats Rate(Spot[] spots, int missing)
        {
            var s = new Stats { Complete = missing == 0 };
            for (int i = 0; i < _n; i++) if (spots[i].Pose >= 0) s.Rows = Math.Max(s.Rows, spots[i].Y + _p.Items[i].Poses[spots[i].Pose].Height);
            s.LargestFree = LargestFree();
            CountStray(ref s);
            for (int t = 0; t < _types; t++) s.TypeBlocks += Blocks(_typeOcc[t]);
            for (int d = 0; d < _ids; d++) s.IdBlocks += Blocks(_idOcc[d]);
            // First of all no holes: rows are full and the free cells are the last ones. Types and names come after that.
            s.Cost = s.Stray * 4.0 + s.StrayRows * 1.0 + s.Rows * 0.5 * _w - s.LargestFree * 0.1;
            s.Cost += _mode == PackMode.Compact
                ? s.IdBlocks * 0.6 - Contacts(_idOcc) * 0.05
                : s.TypeBlocks * 6.0 + s.IdBlocks * 1.5 - Contacts(_typeOcc) * 0.1 - Contacts(_idOcc) * 0.1;
            s.Cost += missing * 1000.0;
            s.Rank = s.Cost + s.Stray * 1000.0;
            return s;
        }

        /// <summary>Neighbouring cells on the same board: more of them means rounder groups.</summary>
        private int Contacts(ulong[][] boards)
        {
            int sum = 0;
            foreach (ulong[] b in boards)
                for (int y = 0; y < _h; y++)
                    if (b[y] != 0) sum += Bits.Count(b[y] & (b[y] >> 1)) + (y + 1 < _h ? Bits.Count(b[y] & b[y + 1]) : 0);
            return sum;
        }

        private void CountStray(ref Stats s)
        {
            int free = 0, end = -1;
            for (int y = 0; y < _h; y++) free += Bits.Count(~_occ[y] & _full);
            for (int y = _h - 1; y >= 0; y--)
            {
                ulong usable = ~_p.Blocked[y] & _full, tail = usable;
                int room = Bits.Count(usable);
                for (int skip = room - free; skip > 0 && tail != 0; skip--) tail &= tail - 1;   // the row where the tail begins
                free = Math.Max(0, free - room);
                if (free == 0 && end < 0) end = y;
                int stray = Bits.Count(~_occ[y] & usable & ~tail);
                s.Stray += stray;
                if (end >= 0) s.StrayRows += stray * (end - y);
            }
        }

        private int Blocks(ulong[] board)
        {
            Array.Copy(board, _left, _h);
            int blocks = 0;
            for (int y0 = 0; y0 < _h; y0++)
                while (_left[y0] != 0)
                {
                    blocks++;
                    Array.Clear(_fill, 0, _h);
                    _fill[y0] = _left[y0] & (~_left[y0] + 1);
                    int top = y0, bottom = y0;
                    bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        for (int y = top; y <= bottom; y++)
                        {
                            ulong f = _fill[y], n = f | (f << 1) | (f >> 1);
                            if (y > 0) n |= _fill[y - 1];
                            if (y + 1 < _h) n |= _fill[y + 1];
                            n &= _left[y];
                            if (n == f) continue;
                            _fill[y] = n; grew = true;
                            if (y == bottom && bottom + 1 < _h) bottom++;
                            if (y == top && top > 0) top--;
                        }
                        if (bottom == y0 && bottom + 1 < _h) { bottom++; grew = true; }
                    }
                    for (int y = top; y <= bottom; y++) _left[y] &= ~_fill[y];
                }
            return blocks;
        }

        private int LargestFree()
        {
            Array.Clear(_heights, 0, _w + 1);
            int best = 0;
            for (int y = 0; y < _h; y++)
            {
                ulong o = _occ[y];
                for (int x = 0; x < _w; x++) _heights[x] = (o >> x & 1) == 0 ? _heights[x] + 1 : 0;
                int depth = 0;
                for (int x = 0; x <= _w; x++)
                {
                    int height = x < _w ? _heights[x] : 0;
                    while (depth > 0 && _heights[_stack[depth - 1]] >= height)
                    {
                        int tall = _heights[_stack[--depth]], from = depth > 0 ? _stack[depth - 1] + 1 : 0;
                        best = Math.Max(best, tall * (x - from));
                    }
                    _stack[depth++] = x;
                }
            }
            return best;
        }
    }
}
