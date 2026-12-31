// Uploads the title and the description of the Workshop page in every language, and the GIF from the game to its images.
// What is on the page already is left alone.
// The Steam client has to be running, signed in as the owner of the item. Argument: the workshop folder.
using System.Security.Cryptography;
using System.Text;
using Steamworks;

const uint AppId = 4348910;
const string GifStem = "in-game";
const int MaxBytes = 7999;            // Steam's limit for a description, in UTF-8
const int MaxTitleBytes = 128;        // and for a title
const int MaxImageBytes = 1 << 20;    // and for an image
// Players look for a sort, not for this name, so the titles say what the mod does. In the game it is just Snug Sort.
var pages = new[]
{
    ("english", "Snug Sort: Compact Inventory Sort", "description.txt"),
    ("russian", "Snug Sort: компактная сортировка инвентаря", "description.ru.txt"),
    ("schinese", "Snug Sort：紧凑整理背包与仓库", "description.zh.txt"),
};

if (args.Length != 1) return Fail("Usage: WorkshopPage <workshop folder>");
if (!ulong.TryParse(File.ReadAllText(Path.Combine(args[0], "item-id.txt")).Trim(), out ulong id) || id == 0) return Fail("item-id.txt holds no item number.");
var item = new PublishedFileId_t(id);

// Everything is checked before anything is sent.
var texts = new List<(string language, string title, string text)>();
foreach (var (language, title, file) in pages)
{
    if (Encoding.UTF8.GetByteCount(title) > MaxTitleBytes) return Fail($"{language}: the title is longer than {MaxTitleBytes} bytes.");
    string text = Clean(File.ReadAllText(Path.Combine(args[0], file)));
    int bytes = Encoding.UTF8.GetByteCount(text);
    if (bytes == 0 || bytes > MaxBytes) return Fail($"{file} has {bytes} bytes, allowed are 1 to {MaxBytes}.");
    texts.Add((language, title, text));
}
byte[] gif = File.ReadAllBytes(Path.Combine(args[0], GifStem + ".gif"));
if (gif.Length == 0 || gif.Length >= MaxImageBytes) return Fail($"{GifStem}.gif has {gif.Length} bytes, it has to be smaller than {MaxImageBytes}.");
// The name on the page tells the content, so a changed GIF is noticed without downloading the old one.
string gifName = $"{GifStem}-{Convert.ToHexString(SHA256.HashData(gif))[..8].ToLowerInvariant()}";

Environment.SetEnvironmentVariable("SteamAppId", AppId.ToString());   // SteamAPI.Init reads it when Steam did not start the program
if (!SteamAPI.Init()) return Fail("No connection to Steam. Start the Steam client and sign in as the owner of the mod.");
try
{
    foreach (var (language, title, text) in texts)
    {
        if (OnPage(language) is [var oldTitle, var description] && oldTitle == title && Clean(description) == text) { Console.WriteLine($"{language}: already up to date"); continue; }
        UGCUpdateHandle_t update = SteamUGC.StartItemUpdate(new AppId_t(AppId), item);
        if (!SteamUGC.SetItemUpdateLanguage(update, language) || !SteamUGC.SetItemTitle(update, title) || !SteamUGC.SetItemDescription(update, text))
            return Fail($"{language}: Steam did not take the text.");
        if (Submit(update) is string why) return Fail($"{language}: not uploaded, Steam says: {why}");
        Console.WriteLine($"{language}: uploaded");
    }
    return UpdateGif();
}
finally { SteamAPI.Shutdown(); }

int UpdateGif()
{
    // Without knowing what is there, every run would add one more copy.
    if (Images() is not { } images) return Fail("GIF: not uploaded, Steam does not tell which images the page has.");
    if (images.Any(name => name != null && name.Contains(gifName))) { Console.WriteLine("GIF: already up to date"); return 0; }
    if (images.Contains("")) return Fail($"GIF: not uploaded, Steam does not tell the names of the images. If {GifStem}.gif is missing on the page, add it by hand.");

    DirectoryInfo folder = Directory.CreateTempSubdirectory("snug-sort-");
    try
    {
        string file = Path.Combine(folder.FullName, gifName + ".gif");
        File.WriteAllBytes(file, gif);
        UGCUpdateHandle_t update = SteamUGC.StartItemUpdate(new AppId_t(AppId), item);
        // Older versions of the GIF go, also one added by hand. The last one first, so that the other numbers stay right.
        for (int i = images.Count - 1; i >= 0; i--)
            if (images[i] is string name && (name.Contains(GifStem + "-") || name.EndsWith(GifStem + ".gif")) && !SteamUGC.RemoveItemPreview(update, (uint)i))
                return Fail("GIF: Steam did not remove the old one.");
        if (!SteamUGC.AddItemPreviewFile(update, file, EItemPreviewType.k_EItemPreviewType_Image)) return Fail("GIF: Steam did not take the file.");
        if (Submit(update) is string why) return Fail($"GIF: not uploaded, Steam says: {why}");
        Console.WriteLine("GIF: uploaded");
        return 0;
    }
    finally { folder.Delete(true); }
}

static int Fail(string why) { Console.Error.WriteLine(why); return 1; }

static string Clean(string text) => text.Replace("\r\n", "\n").Trim();

// Null when it went well, otherwise what Steam says.
static string? Submit(UGCUpdateHandle_t update)
{
    var result = Wait<SubmitItemUpdateResult_t>(SteamUGC.SubmitItemUpdate(update, null));   // null: no entry in the change notes
    return result?.m_eResult == EResult.k_EResultOK ? null : result?.m_eResult.ToString() ?? "no answer";
}

// The title and the description the page has now; null when Steam does not tell, and then the text is uploaded.
string[]? OnPage(string language) => Ask(
    query => { SteamUGC.SetLanguage(query, language); SteamUGC.SetReturnLongDescription(query, true); },
    (_, details) => new[] { details.m_rgchTitle, details.m_rgchDescription });

// The file names of the images below the main picture, in their order; null in the place of a video.
List<string?>? Images() => Ask(
    query => SteamUGC.SetReturnAdditionalPreviews(query, true),
    (query, details) =>
    {
        var names = new List<string?>();
        uint count = SteamUGC.GetQueryUGCNumAdditionalPreviews(query, 0);
        for (uint i = 0; i < count; i++)
        {
            bool known = SteamUGC.GetQueryUGCAdditionalPreview(query, 0, i, out _, 1024, out string name, 1024, out EItemPreviewType type);
            names.Add(!known ? "" : type == EItemPreviewType.k_EItemPreviewType_Image ? name ?? "" : null);
        }
        return names;
    });

T? Ask<T>(Action<UGCQueryHandle_t> prepare, Func<UGCQueryHandle_t, SteamUGCDetails_t, T> read) where T : class
{
    UGCQueryHandle_t query = SteamUGC.CreateQueryUGCDetailsRequest(new[] { item }, 1);
    try
    {
        prepare(query);
        SteamUGC.SetAllowCachedResponse(query, 0);
        var done = Wait<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(query));
        if (done?.m_eResult != EResult.k_EResultOK || !SteamUGC.GetQueryUGCResult(query, 0, out SteamUGCDetails_t details) || details.m_eResult != EResult.k_EResultOK) return null;
        return read(query, details);
    }
    finally { SteamUGC.ReleaseQueryUGCRequest(query); }
}

static T? Wait<T>(SteamAPICall_t request) where T : struct
{
    T? answer = null;
    bool over = false;
    using var call = CallResult<T>.Create((result, failed) => { answer = failed ? null : result; over = true; });
    call.Set(request);
    for (DateTime until = DateTime.UtcNow.AddMinutes(1); !over && DateTime.UtcNow < until; Thread.Sleep(50)) SteamAPI.RunCallbacks();
    return answer;
}
