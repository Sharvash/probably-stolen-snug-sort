using SnugSort.Core;

/// <summary>A 24x10 store inventory with 228 of 240 cells taken, read off a player's screenshot. The types are partly guessed.</summary>
static class RealBox
{
    // id type x y width height
    const string Items = @"
pitcher HOUSEHOLD_GOOD 0 0 4 3|glass HOUSEHOLD_GOOD 4 0 2 1|glass HOUSEHOLD_GOOD 4 1 2 1|cylinder_l TOOL 4 2 2 1|tin HOUSEHOLD_GOOD 6 0 2 1|tin HOUSEHOLD_GOOD 6 1 2 1|tin HOUSEHOLD_GOOD 6 2 2 1
pink HOUSEHOLD_GOOD 8 0 1 1|pink HOUSEHOLD_GOOD 9 0 1 1|pink HOUSEHOLD_GOOD 10 0 1 1|blue HOUSEHOLD_GOOD 11 0 2 1|red HOUSEHOLD_GOOD 13 0 2 1|red HOUSEHOLD_GOOD 15 0 1 2|water_l HOUSEHOLD_GOOD 16 0 4 1|glass HOUSEHOLD_GOOD 20 0 2 1|glass HOUSEHOLD_GOOD 22 0 2 1
pink HOUSEHOLD_GOOD 8 1 1 1|red HOUSEHOLD_GOOD 9 1 2 1|blue HOUSEHOLD_GOOD 11 1 2 1|blue HOUSEHOLD_GOOD 13 1 2 1|red HOUSEHOLD_GOOD 16 1 2 1|red HOUSEHOLD_GOOD 18 1 1 2|orange HOUSEHOLD_GOOD 19 1 2 1|orange HOUSEHOLD_GOOD 21 1 2 1|pink HOUSEHOLD_GOOD 23 1 1 1
pill MEDICAL 8 2 1 1|pill MEDICAL 9 2 1 1|screws MATERIAL 10 2 2 2|glass HOUSEHOLD_GOOD 12 2 1 2|cylinder_s TOOL 13 2 1 2|blue HOUSEHOLD_GOOD 14 2 2 1|red HOUSEHOLD_GOOD 16 2 2 1|orange HOUSEHOLD_GOOD 19 2 2 1|oven MACHINE 21 2 3 3
dropper_p TOOL 0 3 2 1|pipette TOOL 2 3 2 1|paper HOUSEHOLD_GOOD 4 3 2 2|blue HOUSEHOLD_GOOD 6 3 1 2|blue HOUSEHOLD_GOOD 7 3 2 1|pill MEDICAL 9 3 1 1|orange HOUSEHOLD_GOOD 14 3 1 2|analyzer MACHINE 15 3 3 3|heater MACHINE 18 3 3 3
dropper_t TOOL 0 4 2 1|cylinder_m TOOL 2 4 2 1|bandage_t MEDICAL 7 4 2 1|bandage_p MEDICAL 9 4 2 1|wire MATERIAL 11 4 2 2|orange HOUSEHOLD_GOOD 13 4 1 2
fanny STORAGE 0 5 3 2|beer JUNK 3 5 4 1|pill MEDICAL 7 5 1 1|pill MEDICAL 8 5 1 1|perfume LUXURY_ITEM 9 5 2 2|filter TOOL 14 5 1 2|centrifuge MACHINE 21 5 3 3
backpack STORAGE 3 6 4 3|pill MEDICAL 8 6 1 1|tube WATER_PURIFICATION_SUPPLY 11 6 3 1|book DOCUMENT 15 6 3 2|tablet TOOL 18 6 3 2
crate_s STORAGE 0 7 2 2|crate_l STORAGE 7 7 3 3|server MACHINE 10 7 3 3|fruit FOOD 13 7 2 2|fruit FOOD 15 8 2 2|multitool TOOL 17 8 3 2|rack MACHINE 20 8 4 2";

    public static PackProblem Load()
    {
        var p = new PackProblem { Width = 24, Height = 10, Blocked = new ulong[10] };
        p.Items = Items.Split('|', '\n').Select(s => s.Trim()).Where(s => s.Length > 0).Select(s =>
        {
            var f = s.Split(' '); int x = int.Parse(f[2]), y = int.Parse(f[3]), w = int.Parse(f[4]), h = int.Parse(f[5]);
            Pose Rect(int o, int a, int b) => new Pose(o, Enumerable.Repeat((1UL << a) - 1, b).ToArray());
            return new PackItem { Id = f[0], Type = f[1], Start = new Spot(0, x, y), Poses = w == h ? new[] { Rect(0, w, h) } : new[] { Rect(0, w, h), Rect(1, h, w) } };
        }).ToArray();
        return p;
    }
}
