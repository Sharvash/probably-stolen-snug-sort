using SnugSort.Core;

// Checks every layout cell by cell, independently of the packer's bit boards, and measures the packing.
int budget = args.Length > 0 ? int.Parse(args[0]) : 700, cases = args.Length > 1 ? int.Parse(args[1]) : 12;
var shapes = new[] { "#", "##", "##/##", "###", "###/###", "##/##/##", "####/####", "###/###/###", "##/#.", "###/#..", "####", "#####/##...", "####/####/####" };
int bad = GameTests.Run();

Pose[] Poses(string s, bool flip)
{
    var g = s.Split('/').Select(r => r.ToCharArray()).ToArray();
    var list = new List<Pose>();
    for (int f = 0; f < (flip ? 2 : 1); f++)
        for (int o = 0; o < 4; o++)
        {
            int w = g[0].Length, h = g.Length;
            var cells = new List<(int x, int y)>();
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (g[y][x] == '#')
            { int a = f == 1 ? w - 1 - x : x, b = y, ww = w, hh = h; for (int k = 0; k < o; k++) { (a, b) = (hh - 1 - b, a); (ww, hh) = (hh, ww); } cells.Add((a, b)); }
            var rows = new ulong[cells.Max(c => c.y) + 1];
            foreach (var c in cells) rows[c.y] |= 1UL << c.x;
            var p = new Pose(o, rows);
            if (!list.Any(q => q.SameCells(p))) list.Add(p);
        }
    return list.ToArray();
}

bool Valid(PackProblem p, Spot[] spots)
{
    var used = new bool[p.Width, p.Height];
    for (int y = 0; y < p.Height; y++) for (int x = 0; x < p.Width; x++) used[x, y] = (p.Blocked[y] >> x & 1) != 0;
    for (int i = 0; i < spots.Length; i++)
    {
        var pose = p.Items[i].Poses[spots[i].Pose];
        for (int y = 0; y < pose.Height; y++) for (int x = 0; x < 64; x++) if ((pose.Rows[y] >> x & 1) != 0)
        {
            int xx = x + spots[i].X, yy = y + spots[i].Y;
            if (xx < 0 || yy < 0 || xx >= p.Width || yy >= p.Height || used[xx, yy]) return false;
            used[xx, yy] = true;
        }
    }
    return true;
}

// Shelf packing as the vanilla sort is described: rows of items on a common line, big ones first, no rotation.
bool Shelf(PackProblem p, Spot[] spots)
{
    int x = 0, y = 0, tall = 0;
    foreach (int i in Enumerable.Range(0, p.Items.Length).OrderByDescending(i => p.Items[i].Poses[0].Area).ThenBy(i => p.Items[i].Id))
    {
        var q = p.Items[i].Poses[0];
        if (x + q.Width > p.Width) { x = 0; y += tall; tall = 0; }
        if (y + q.Height > p.Height) return false;
        spots[i] = new Spot(0, x, y); x += q.Width; tall = Math.Max(tall, q.Height);
    }
    return true;
}

string Draw(PackProblem p, Spot[] spots, Func<PackItem, char> letter)
{
    var g = Enumerable.Range(0, p.Height).Select(y => Enumerable.Range(0, p.Width).Select(x => (p.Blocked[y] >> x & 1) != 0 ? '#' : '.').ToArray()).ToArray();
    for (int i = 0; i < spots.Length; i++) { var q = p.Items[i].Poses[spots[i].Pose]; for (int y = 0; y < q.Height; y++) for (int x = 0; x < q.Width; x++) if ((q.Rows[y] >> x & 1) != 0) g[y + spots[i].Y][x + spots[i].X] = letter(p.Items[i]); }
    return string.Join("\n", g.Select(r => new string(r)));
}

// A satchel with two 3x2 items lying side by side: a third one has to fit after sorting, unless items may not be turned.
foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
    foreach (bool turn in new[] { true, false })
    {
        PackItem Part(int x) => new PackItem { Id = "part", Type = "TOOL", Start = new Spot(0, x, 0), Poses = turn ? Poses("###/###", false) : Poses("###/###", false).Take(1).ToArray() };
        var bag = new PackProblem { Width = 6, Height = 3, Blocked = new ulong[3], Items = new[] { Part(0), Part(3) } };
        var r = new Packer(bag, mode).Solve(300);
        var rows = Draw(bag, r.Spots, _ => 'x').Split('\n');
        bool third = Enumerable.Range(0, 5).Any(x => rows.All(row => row.Substring(x, 2) == ".."));
        bool ok = Valid(bag, r.Spots) && third == turn;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}satchel, {mode}, turning {(turn ? "on: a third item fits" : "off: the layout is kept valid")}");
    }

// Few large items in a nearly full box: they often cannot be packed around one block of all free cells. Even then the free
// cells must not end up as a line that takes nothing, and there must not be less room than before.
{
    var sizes = new[] { "##/##", "###/###", "###/###/###", "####/####", "####/####/####", "#####/#####/#####", "####/####/####/####" };
    foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
    {
        int lines = 0, less = 0, invalid = 0;
        const int boxes = 30;
        for (int seed = 0; seed < boxes; seed++)
        {
            var rnd = new Random(seed * 31 + 24);
            var p = new PackProblem { Width = 24, Height = 10, Blocked = new ulong[10] };
            var list = new List<PackItem>();
            var used = new bool[24, 10];
            int left = 240;
            for (int k = 0; k < 600; k++)
            {
                string size = sizes[k < 300 ? rnd.Next(1, sizes.Length) : rnd.Next(sizes.Length)];
                var poses = Poses(size, false);
                if (rnd.Next(2) == 0) Array.Reverse(poses);
                Pose q = poses[0];
                if (left - q.Area < 15) continue;
                bool Free(int x, int y) => Enumerable.Range(0, q.Height).All(b => Enumerable.Range(0, q.Width).All(a => !used[x + a, y + b]));
                var spot = (from y in Enumerable.Range(0, 11 - q.Height) from x in Enumerable.Range(0, 25 - q.Width) where Free(x, y) select ((int x, int y)?)(x, y)).FirstOrDefault();
                if (spot == null) continue;
                for (int b = 0; b < q.Height; b++) for (int a = 0; a < q.Width; a++) used[spot.Value.x + a, spot.Value.y + b] = true;
                left -= q.Area;
                list.Add(new PackItem { Id = size, Type = size.Split('/')[0], Poses = poses, Start = new Spot(0, spot.Value.x, spot.Value.y) });
            }
            p.Items = list.ToArray();
            var r = new Packer(p, mode).Solve(1000);
            if (!Valid(p, r.Spots)) { invalid++; continue; }
            var g = Draw(p, r.Spots, _ => 'x').Split('\n');
            if (!Enumerable.Range(0, 9).Any(y => Enumerable.Range(0, 23).Any(x => g[y].Substring(x, 2) == ".." && g[y + 1].Substring(x, 2) == ".."))) lines++;
            if (r.After.Room < r.Before.Room) less++;
        }
        bool ok = lines == 0 && less == 0 && invalid == 0;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}large items, {mode}, {boxes} boxes: only a line left {lines}, less room than before {less}, invalid {invalid}");
    }
}

// Pinned items fill the bottom right corner: the free cells have to become a 5x3 block between them.
var pinnedBox = RealBox.LoadPinned();
foreach (int ms in new[] { 150, 300, 1000, 3000 })
    foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
    {
        var r = new Packer(pinnedBox, mode).Solve(ms);
        bool ok = Valid(pinnedBox, r.Spots) && r.Improved && r.After.Stray == 0 && r.After.LargestFree == 15 && r.After.Room > r.Before.Room;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}pinned container, {mode}, {ms} ms: {r.Before} -> {r.After}, {r.Tries} tries");
        if (ms == 3000) Console.WriteLine(Draw(pinnedBox, r.Spots, i => i.Id[0]));
    }

// A few items strewn about a large container are gathered at the top, also when that leaves a little less room for large items.
foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
{
    int apart = 0, again = 0, invalid = 0;
    const int boxes = 60;
    for (int seed = 0; seed < boxes; seed++)
    {
        var rnd = new Random(seed * 13 + 5);
        var p = new PackProblem { Width = 12, Height = 8, Blocked = new ulong[8] };
        var used = new bool[12, 8];
        var list = new List<PackItem>();
        for (int count = 2 + rnd.Next(3); list.Count < count;)
        {
            string size = new[] { "##", "###", "##/##", "###/###" }[rnd.Next(4)];
            Pose[] poses = Poses(size, false);
            int w = poses[0].Width, h = poses[0].Height, x = rnd.Next(13 - w), y = rnd.Next(9 - h);
            if (Enumerable.Range(0, w * h).Any(c => used[x + c % w, y + c / w])) continue;
            for (int c = 0; c < w * h; c++) used[x + c % w, y + c / w] = true;
            list.Add(new PackItem { Id = size, Type = size, Poses = poses, Start = new Spot(0, x, y) });
        }
        p.Items = list.ToArray();
        var r = Packer.Settle(p, mode, 200);
        if (!Valid(p, r.Spots)) { invalid++; continue; }
        if (r.After.Rows > 3) apart++;
        var sorted = new PackProblem { Width = 12, Height = 8, Blocked = p.Blocked, Items = p.Items.Select((it, i) => {
            var now = it.Poses[r.Spots[i].Pose];
            return new PackItem { Id = it.Id, Type = it.Type, Start = new Spot(0, r.Spots[i].X, r.Spots[i].Y), Poses = new[] { now }.Concat(it.Poses.Where(q => q != now)).ToArray() }; }).ToArray() };
        if (Packer.Settle(sorted, mode, 200).Improved) again++;
    }
    bool ok = apart == 0 && invalid == 0 && again == 0;
    if (!ok) bad++;
    Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}few items, {mode}, {boxes} boxes: left apart {apart}, moved again by a second sort {again}, invalid {invalid}");
}

// Items of the same name should lie the same way. In these containers there is always a layout where nearly all of them do.
foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
{
    int across = 0, before = 0, holes = 0, invalid = 0, items = 0;
    for (int seed = 0; seed < 20; seed++)
    {
        var rnd = new Random(seed * 17 + 3);
        var p = new PackProblem { Width = 17, Height = 10, Blocked = new ulong[10] };
        var used = new bool[17, 10];
        var list = new List<PackItem>();
        for (int k = 0, left = 170; k < 4000 && left > 45; k++)
        {
            string size = new[] { "###", "##", "###/###", "#####", "##/#.", "##/##" }[rnd.Next(6)];
            Pose[] poses = Poses(size, false);
            int turn = rnd.Next(poses.Length); (poses[0], poses[turn]) = (poses[turn], poses[0]);
            Pose q = poses[0];
            int x = rnd.Next(18 - q.Width), y = rnd.Next(11 - q.Height);
            bool Set(int c) => (q.Rows[c / q.Width] >> (c % q.Width) & 1) != 0;
            var cells = Enumerable.Range(0, q.Width * q.Height).Where(Set).Select(c => (x: x + c % q.Width, y: y + c / q.Width)).ToArray();
            if (cells.Any(c => used[c.x, c.y])) continue;
            foreach (var c in cells) used[c.x, c.y] = true;
            left -= q.Area;
            list.Add(new PackItem { Id = size, Type = size, Poses = poses, Start = new Spot(0, x, y) });
        }
        p.Items = list.ToArray();
        var r = Packer.Settle(p, mode, 1000);
        if (!Valid(p, r.Spots)) { invalid++; continue; }
        across += r.After.Across; before += r.Before.Across; holes += r.After.Stray; items += list.Count;
    }
    bool ok = invalid == 0 && holes == 0 && across * 20 <= items;
    if (!ok) bad++;
    Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}same way, {mode}, {items} items in 20 boxes: across {before} -> {across}, holes {holes}, invalid {invalid}");
}

// Sorting by type has to work after a compact sort too, although there are no holes left to fill.
{
    int stuck = 0, invalid = 0, compactBlocks = 0, typeBlocks = 0;
    const int boxes = 12;
    for (int seed = 0; seed < boxes; seed++)
    {
        var rnd = new Random(seed * 29 + 11);
        int w = seed % 2 == 0 ? 24 : 30, h = seed % 2 == 0 ? 10 : 20;
        var kinds = Enumerable.Range(0, 14).Select(k => (id: "id" + k, type: "ABCDEF"[k % 6].ToString(), size: new[] { "#", "##", "##/##", "###", "###/###", "####/####" }[rnd.Next(6)])).ToArray();
        var used = new bool[w, h];
        var list = new List<PackItem>();
        for (int k = 0, left = w * h; k < 20000 && left > w * h / 4; k++)
        {
            var kind = kinds[rnd.Next(kinds.Length)];
            Pose[] poses = Poses(kind.size, false);
            int pw = poses[0].Width, ph = poses[0].Height, x = rnd.Next(w + 1 - pw), y = rnd.Next(h + 1 - ph);
            if (Enumerable.Range(0, pw * ph).Any(c => used[x + c % pw, y + c / pw])) continue;
            for (int c = 0; c < pw * ph; c++) used[x + c % pw, y + c / pw] = true;
            left -= pw * ph;
            list.Add(new PackItem { Id = kind.id, Type = kind.type, Poses = poses, Start = new Spot(0, x, y) });
        }
        var p = new PackProblem { Width = w, Height = h, Blocked = new ulong[h], Items = list.ToArray() };
        var compact = Packer.Settle(p, PackMode.Compact, 1000);
        var next = new PackProblem { Width = w, Height = h, Blocked = p.Blocked, Items = p.Items.Select((it, i) => {
            var now = it.Poses[compact.Spots[i].Pose];
            return new PackItem { Id = it.Id, Type = it.Type, Start = new Spot(0, compact.Spots[i].X, compact.Spots[i].Y), Poses = new[] { now }.Concat(it.Poses.Where(q => q != now)).ToArray() }; }).ToArray() };
        var byType = Packer.Settle(next, PackMode.ByType, 1000);
        if (!Valid(p, compact.Spots) || !Valid(next, byType.Spots)) { invalid++; continue; }
        if (!byType.Improved) stuck++;
        compactBlocks += byType.Before.TypeBlocks; typeBlocks += byType.After.TypeBlocks;
    }
    bool ok = invalid == 0 && stuck == 0 && typeBlocks * 4 <= compactBlocks * 3;
    if (!ok) bad++;
    Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}by type after compact, {boxes} boxes: type blocks {compactBlocks} -> {typeBlocks}, nothing moved {stuck}, invalid {invalid}");
}

// Sorting the same container again must find nothing to do: the first sort goes on until nothing gets better.
foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
    foreach (var (name, start) in new[] { ("real", RealBox.Load()), ("pinned", RealBox.LoadPinned()) })
    {
        var first = Packer.Settle(start, mode, 6000);
        var again = new PackProblem { Width = start.Width, Height = start.Height, Blocked = start.Blocked, Items = start.Items.Select((it, i) => {
            var now = it.Poses[first.Spots[i].Pose];
            return new PackItem { Id = it.Id, Type = it.Type, Start = new Spot(0, first.Spots[i].X, first.Spots[i].Y), Poses = new[] { now }.Concat(it.Poses.Where(q => q != now)).ToArray() }; }).ToArray() };
        var second = Packer.Settle(again, mode, 6000);
        bool ok = Valid(start, first.Spots) && first.Improved && first.After.Stray == 0 && !second.Improved;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}sorted twice, {name} container, {mode}: {first.After}, the second sort {(second.Improved ? "moved items again: " + second.After : "leaves it alone")}");
    }

// The game's Mono runs this slower than .NET does here, so the real container also has to work out with much less time.
var box = RealBox.Load();
foreach (int ms in new[] { 150, 300, 1000, 3000 })
    foreach (PackMode mode in new[] { PackMode.Compact, PackMode.ByType })
    {
        var r = new Packer(box, mode).Solve(ms);
        bool ok = Valid(box, r.Spots) && r.After.Stray == 0 && r.After.Room > r.Before.Room;
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "  ok    " : "  FAIL  ")}real container, {mode}, {ms} ms: {r.Before} -> {r.After}, {r.Tries} tries");
        if (ms == 1000) Console.WriteLine(Draw(box, r.Spots, i => (char)(i.Id[0] is 'r' or 'b' or 'o' or 'p' or 'g' && i.Type == "HOUSEHOLD_GOOD" ? i.Id[0] : '-')) + "\n");
        if (ms == 1000) Console.WriteLine(Draw(box, r.Spots, i => i.Type == "MACHINE" ? 'M' : i.Type == "MATERIAL" ? 'A' : i.Type == "MEDICAL" ? '+' : i.Type[0]));
    }

foreach (var (w, h, fill, walls) in new[] { (8, 6, .75, 0), (12, 8, .7, 0), (12, 8, .85, 0), (24, 10, .7, 0), (24, 10, .85, 4), (30, 30, .75, 0) })
{
    double sr = 0, sf = 0, sh = 0, ch = 0, th = 0, lb = 0, cr = 0, cf = 0, ct = 0, tr = 0, tf = 0, tt = 0, shelfTypes = 0, types = 0; int n = 0, items = 0, tries = 0; long ms = 0;
    for (int seed = 0; n < cases && seed < 2000; seed++)
    {
        var rnd = new Random(seed * 7919 + w * h);
        var kinds = Enumerable.Range(0, 5 + w).Select(k => (id: "id" + k, type: "ABCDEF"[rnd.Next(6)].ToString(), poses: Poses(shapes[rnd.Next(shapes.Length)], false))).ToArray();
        var p = new PackProblem { Width = w, Height = h, Blocked = new ulong[h] };
        var list = new List<PackItem>(); int area = 0;
        while (true) { var k = kinds[rnd.Next(kinds.Length)]; if (area + k.poses[0].Area > w * h * fill) break; area += k.poses[0].Area; list.Add(new PackItem { Id = k.id, Type = k.type, Poses = k.poses }); }
        p.Items = list.ToArray();
        var spots = new Spot[list.Count];
        if (!Shelf(p, spots)) continue;                      // the shelf layout is the starting point, so it has to exist
        for (int i = 0; i < spots.Length; i++) p.Items[i].Start = spots[i];
        for (int k = 0; k < walls; k++) { int x = rnd.Next(w), y = rnd.Next(h); var probe = Draw(p, spots, _ => '*').Split('\n'); if (probe[y][x] == '.') p.Blocked[y] |= 1UL << x; }
        n++; items += list.Count;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var c = new Packer(p, PackMode.Compact).Solve(budget); ms = Math.Max(ms, clock.ElapsedMilliseconds);
        var t = new Packer(p, PackMode.ByType).Solve(budget);
        if (!Valid(p, c.Spots) || !Valid(p, t.Spots) || c.After.Rank > c.Before.Rank || t.After.Rank > t.Before.Rank) { bad++; Console.WriteLine($"INVALID {w}x{h} seed {seed}"); }
        tries += c.Tries; lb += Math.Ceiling(area / (double)w);
        sh += c.Before.Stray; ch += c.After.Stray; th += t.After.Stray; sr += c.Before.Rows; sf += c.Before.LargestFree; shelfTypes += c.Before.TypeBlocks; types += list.Select(i => i.Type).Distinct().Count();
        cr += c.After.Rows; cf += c.After.LargestFree; ct += c.After.TypeBlocks; tr += t.After.Rows; tf += t.After.LargestFree; tt += t.After.TypeBlocks;
        if (n == 1 && (w == 12 || w == 24) && fill < .8)
            Console.WriteLine($"shelf:\n{Draw(p, spots, i => i.Type[0])}\ncompact:\n{Draw(p, c.Spots, i => i.Type[0])}\nby type:\n{Draw(p, t.Spots, i => i.Type[0])}\n");
    }
    if (n == 0) { Console.WriteLine($"{w}x{h} fill {fill}: no case where shelves fit"); continue; }
    Console.WriteLine($"{w}x{h} fill {fill:P0} walls {walls}, {n} cases, ~{items / n} items, {tries / n} tries, max {ms} ms | rows: bound {lb / n:F1} shelf {sr / n:F1} compact {cr / n:F1} type {tr / n:F1} | holes: {sh / n:F1} / {ch / n:F1} / {th / n:F1} | largest free: {sf / n:F0} / {cf / n:F0} / {tf / n:F0} | type blocks (min {types / n:F1}): {shelfTypes / n:F1} / {ct / n:F1} / {tt / n:F1}");
}
Console.WriteLine(bad == 0 ? "OK: every layout is valid and no worse than the start" : $"FAILED: {bad}");
return bad;
