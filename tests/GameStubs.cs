// Stand-ins for the few game types the mod touches, enough to compile and run it without the game.
// Names and behaviour follow the modding guide and the MIT-licensed SmartInventoryArrange; the real game may differ.
using System.Threading;

namespace UnityEngine { public class GameObject { public string tag = ""; } }

public interface IMod { void Init(ModManifest manifest); void OnEnable(); void OnDisable(); }
public class ModManifest { public string ID = "snug_sort"; }
public class ModLog
{
    public static readonly List<string> Lines = new();
    public ModLog(ModManifest m) { }
    public void Log(object o) => Lines.Add("I " + o);
    public void Warning(object o) => Lines.Add("W " + o);
    public void Error(object o) => Lines.Add("E " + o);
}
public class ConfigEntry<T> { public T Value = default!; }
public class ModConfig
{
    public ConfigEntry<bool> Define(string key, bool value, string section, Func<string> label, Func<string>? tooltip = null, bool requiresRestart = false) => new() { Value = value };
    public ConfigEntry<string> Define(string key, string value, string section, Func<string> label, string[]? choices = null, Func<string>? tooltip = null, bool requiresRestart = false) => new() { Value = value };
    public ConfigEntry<int> Define(string key, int value, string section, Func<string> label, int? min = null, int? max = null, Func<string>? tooltip = null, bool requiresRestart = false) => new() { Value = value };
}
public static class ModHelper
{
    public static Action? WhileSolving;
    public static ModConfig GetConfig(string id) => new();
    public static string GetLocalized(string id, string key, params object[] args) => key;
    public static bool RunInBackground(string id, Action<CancellationToken> work, Action? onFinished = null)
    {
        var t = new Thread(() => work(CancellationToken.None)); t.Start(); t.Join();
        var hook = WhileSolving; WhileSolving = null; hook?.Invoke();
        onFinished?.Invoke();
        return true;
    }
}

public class TagSystem { }
public class GridShape
{
    public int minX, minY, orientation; public bool flipped, box;
    public int w, h, pad; public HashSet<(int, int)> cells = new();
    public int globalWidth => (orientation % 2 == 0 ? w : h) + pad;
    public int globalHeight => (orientation % 2 == 0 ? h : w) + pad;
    public int width => globalWidth; public int height => globalHeight;
    IEnumerable<(int x, int y)> Turned() => cells.Select(c => { int x = flipped ? w - 1 - c.Item1 : c.Item1, y = c.Item2; var r = orientation switch { 0 => (x, y), 1 => (y, w - 1 - x), 2 => (w - 1 - x, h - 1 - y), _ => (h - 1 - y, x) }; return (r.Item1 + pad, r.Item2 + pad); });
    public int Get(int x, int y) => box ? (x < minX || y < minY || x >= minX + w || y >= minY + h || cells.Contains((x - minX, y - minY)) ? 1 : 0) : Turned().Contains((x - minX, y - minY)) ? 1 : 0;
    public IEnumerable<(int x, int y)> World() => Turned().Select(c => (c.x + minX, c.y + minY));
    public GridShape Clone() => (GridShape)MemberwiseClone();
}
public class GridShapeBuilder
{
    readonly GridShape s;
    public GridShapeBuilder(GridShape from) { s = from.Clone(); }
    public GridShapeBuilder SetOrientation(int o) { s.orientation = o; return this; }
    public GridShapeBuilder SetPosition(int x, int y) { s.minX = x; s.minY = y; return this; }
    public GridShape Build() => s.Clone();
}
public class GameItem
{
    public string identifier = ""; public List<string> itemTypes = new(); public GridShape modifiedShape = new(); public TagSystem state = new();
    public GameGridInventory? parentInventory; public PixelWindow? contentWindow; public bool Pinned, Locked;
    public bool MayRemove() => !Locked;
}
public class PixelElement { public int widthPixels, heightPixels; public Handler handler = new(); }
public class Handler { public UnityEngine.GameObject gameObject = new(); }
public class GameGridInventory : PixelElement
{
    public GridShape inventoryShape = new(); public List<GameItem> childItems = new(); public int Redraws;
    public Func<GameItem, GridShape, bool>? Rule;
    bool Fits(GameItem item, GridShape s, Func<GameItem, bool> skip)
    {
        var taken = childItems.Where(i => i != item && !skip(i)).SelectMany(i => i.modifiedShape.World()).ToHashSet();
        return s.World().All(c => inventoryShape.Get(c.x, c.y) == 0 && !taken.Contains(c));
    }
    public bool CheckShapePlacement(GameItem item, GridShape s, List<GameItem> ignored) => Fits(item, s, ignored.Contains);
    public bool CheckInventorySlotStillValid(GameItem item, GridShape s, TagSystem state) => Fits(item, s, _ => false) && (Rule?.Invoke(item, s) ?? true);
    public void Validate() => Redraws++;
    public void ForceRecomputeDynamicBackground() { }
}
public static class InventorySortHelper
{
    static readonly Dictionary<GameGridInventory, List<(GameItem item, GridShape shape)>> undoSnapshots = new();
    static bool IsAnchored(GameItem item) => item.Pinned;
    public static bool MaySort(GameGridInventory i) => true;
    public static bool CanSort(GameGridInventory i) => true;
    public static bool Undo(GameGridInventory i) { if (!undoSnapshots.Remove(i, out var old)) return false; foreach (var (item, shape) in old) item.modifiedShape = shape; return true; }
}
public class RenderHandler { public enum ColorPalette { White, Blue, LightTurquoise } }
public class RichTextElement : PixelElement
{
    int leftPadding = 1, rightPadding = 1, topPadding = 1, bottomPadding = 1; public int maxCharWidth = 10; public string text = ""; public RenderHandler.ColorPalette color;
    public RichTextElement(bool a, int w, int h, bool b) { widthPixels = w; heightPixels = h; }
    public void SetPadding(int l, int r, int t, int b) { leftPadding = l; rightPadding = r; topPadding = t; bottomPadding = b; }
    public void SetText(string s, int max, RenderHandler.ColorPalette c) { text = s; color = c; }
    public void Validate() { }
}
public class GridPixelElement : PixelElement
{
    int _xSpacing, _ySpacing; readonly Dictionary<(int, int), PixelElement> at = new();
    public int gridWidth, gridHeight, FailAtRow = -1; public bool justifyWidth, searchUsingPriority; public static bool FailNext;
    public GridPixelElement(int w, int h, bool a) { gridWidth = w; gridHeight = h; }
    public GridPixelElement SetSpacing(int x, int y) { _xSpacing = x; _ySpacing = y; return this; }
    public bool AttachPos(PixelElement e, int x, int y) { if (FailNext && y == 3) { FailNext = false; return false; } return at.TryAdd((x, y), e); }
    public PixelElement? GetElement(int x, int y) => at.GetValueOrDefault((x, y));
    public void DetachAll() => at.Clear();
}
public class PixelWindow : PixelElement
{
    public PixelElement? childElement; public bool Visible = true;
    public bool Detach(PixelElement e) { if (childElement != e) return false; childElement = null; return true; }
    public bool Attach(PixelElement e) { if (childElement != null) return false; childElement = e; return true; }
    public void ResizePixels(int w, int h) { widthPixels = w; heightPixels = h; }
    public void Validate() { }
    public void Hide() => Visible = false;
}
public class ItemContextHandler
{
    PixelWindow sortWindow = new() { widthPixels = 104, heightPixels = 90 }; GameGridInventory? currentInventory; RenderHandler.ColorPalette textColor = RenderHandler.ColorPalette.Blue, textSelectColor = RenderHandler.ColorPalette.White; RichTextElement buttonSortSmallEnd;
    public ItemContextHandler(GameGridInventory inv)
    {
        currentInventory = inv; var g = new GridPixelElement(1, 5, false).SetSpacing(0, 1); buttonSortSmallEnd = null!;
        for (int i = 0; i < 5; i++) { var b = new RichTextElement(false, 100, 17, true) { text = "vanilla" + i }; g.AttachPos(b, 0, i); if (i == 3) buttonSortSmallEnd = b; }
        sortWindow.Attach(g);
    }
    public PixelWindow Window => sortWindow;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] void UpdateSelectButtonColor(RichTextElement selectedButton) { }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] void ResetButtonColor() { }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] bool OnEventInit() => true;
    public int Vanilla;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] void TriggerButton(RichTextElement button) { Vanilla++; }
}
