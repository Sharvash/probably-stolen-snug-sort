// Uploads the title and the description of the Workshop page in every language. Texts that are on the page already are left alone.
// The Steam client has to be running, signed in as the owner of the item. Argument: the workshop folder.
using System.Text;
using Steamworks;

const uint AppId = 4348910;
const string Title = "Snug Sort";
const int MaxBytes = 7999;   // Steam's limit for a description, in UTF-8
var pages = new[] { ("english", "description.txt"), ("russian", "description.ru.txt"), ("schinese", "description.zh.txt") };

if (args.Length != 1) return Fail("Usage: WorkshopPage <workshop folder>");
if (!ulong.TryParse(File.ReadAllText(Path.Combine(args[0], "item-id.txt")).Trim(), out ulong id) || id == 0) return Fail("item-id.txt holds no item number.");
var item = new PublishedFileId_t(id);

// All texts are checked before anything is sent.
var texts = new List<(string language, string text)>();
foreach (var (language, file) in pages)
{
    string text = Clean(File.ReadAllText(Path.Combine(args[0], file)));
    int bytes = Encoding.UTF8.GetByteCount(text);
    if (bytes == 0 || bytes > MaxBytes) return Fail($"{file} has {bytes} bytes, allowed are 1 to {MaxBytes}.");
    texts.Add((language, text));
}

Environment.SetEnvironmentVariable("SteamAppId", AppId.ToString());   // SteamAPI.Init reads it when Steam did not start the program
if (!SteamAPI.Init()) return Fail("No connection to Steam. Start the Steam client and sign in as the owner of the mod.");
try
{
    foreach (var (language, text) in texts)
    {
        if (OnPage(language) is var (title, description) && title == Title && Clean(description) == text) { Console.WriteLine($"{language}: already up to date"); continue; }
        UGCUpdateHandle_t update = SteamUGC.StartItemUpdate(new AppId_t(AppId), item);
        if (!SteamUGC.SetItemUpdateLanguage(update, language) || !SteamUGC.SetItemTitle(update, Title) || !SteamUGC.SetItemDescription(update, text))
            return Fail($"{language}: Steam did not take the text.");
        var result = Wait<SubmitItemUpdateResult_t>(SteamUGC.SubmitItemUpdate(update, null));   // null: no entry in the change notes
        if (result?.m_eResult != EResult.k_EResultOK) return Fail($"{language}: not uploaded, Steam says: {result?.m_eResult.ToString() ?? "no answer"}");
        Console.WriteLine($"{language}: uploaded");
    }
    return 0;
}
finally { SteamAPI.Shutdown(); }

static int Fail(string why) { Console.Error.WriteLine(why); return 1; }

static string Clean(string text) => text.Replace("\r\n", "\n").Trim();

// What the page has now; null when Steam does not tell, and then the text is uploaded.
(string title, string description)? OnPage(string language)
{
    UGCQueryHandle_t query = SteamUGC.CreateQueryUGCDetailsRequest(new[] { item }, 1);
    try
    {
        SteamUGC.SetLanguage(query, language);
        SteamUGC.SetReturnLongDescription(query, true);
        SteamUGC.SetAllowCachedResponse(query, 0);
        var done = Wait<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(query));
        if (done?.m_eResult != EResult.k_EResultOK || !SteamUGC.GetQueryUGCResult(query, 0, out SteamUGCDetails_t details) || details.m_eResult != EResult.k_EResultOK) return null;
        return (details.m_rgchTitle, details.m_rgchDescription);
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
