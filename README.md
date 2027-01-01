# Snug Sort

English | [Русский](README.ru.md)

A mod for [Probably Stolen](https://store.steampowered.com/app/4348910/). It adds two rows to a container's sort menu:

- **Top · Compact**: items are packed without gaps, the free cells are gathered at the bottom right, as a block where possible, so that more items fit in.
- **Top · Compact by Type**: weapons with weapons, food with food, free cells at the bottom right as well.

Both keep identical items together where possible.

When item shapes or pinned items make a layout without holes impossible, the mod leaves as few as it can find.

It changes nothing else in the game: no money, no items, no odds. It asks for no permissions and uses neither files nor the network.

![A container before and after sorting](workshop/preview.gif)

In the game, with "Do not move machines" switched on:

![A locker in the game before and after sorting](workshop/in-game.gif)

## Install

Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3862306677), activate the mod in the
game's Mods menu and restart the game. To build it yourself, see below.

## How it works

- Right-click an empty cell of a container and pick one of the two top rows. They are worded like the game's own rows, but turquoise.
- Or point at a container and press the sort key. Set it first in the game's options, under key binds. Whether it sorts compactly or by type is chosen in the mod's settings.
- Items pinned in the game stay where they are. If they are in the way at the bottom right, the free cells may be gathered between them instead. The game's own sorts work as before, and its undo covers this mod too.
- Items are turned (can be switched off in the mod's settings) but never mirrored. Supply crates are not turned.
- The settings offer three sorting qualities: Fast (up to 0.3 s), Normal (up to 1 s) and Best (up to 3 s, for large storage).
- If the game refuses an item's new place, that item stays where it was. On any error the old layout comes back.
- When a sort moves nothing, a short line at the top of the screen says why (can be switched off).
- Machines that depend on their neighbours (power, the Repackager): the mod does not know about neighbours. Pin them, or switch on "Do not move machines" in the settings.

## Build and install on Windows

You need the game, [Git](https://git-scm.com/download/win) and the .NET SDK 8 (`winget install Microsoft.DotNet.SDK.8`). Close the game first.

```powershell
git clone https://github.com/Sharvash/probably-stolen-snug-sort.git
cd probably-stolen-snug-sort
powershell -ExecutionPolicy Bypass -File install.ps1
```

The script finds the game in your Steam libraries, builds the mod and puts it into `Probably Stolen\Mods\SnugSort`.
If it does not find the game, name the folder: `-GameDir "D:\Games\Probably Stolen"`.
Then activate the mod in the Mods menu and restart the game. To update, run `git pull` and `install.ps1` again.

A local copy in `Mods` takes precedence over the Workshop one: delete `Mods\SnugSort` to go back to the subscribed version.

To build without installing: `dotnet build SnugSort.csproj -c Release -p:ManagedDir=<the game's Managed folder>`; the result is in `dist/SnugSort`.
Do not commit the game's files: they must not be redistributed.

## Publish to the Steam Workshop

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1 -Account <Steam login>
```

The script builds the mod, downloads steamcmd on the first run and uploads the mod. The first upload creates a hidden page.
Its number is kept in `workshop/item-id.txt`: commit that file, or the next upload creates a second page.
Before each upload, describe the changes in `workshop/changenote.txt`, in all languages; its first line is the version from `manifest.xml`.
The description and the picture are in `workshop/`, the titles of the page in all languages in `tools/WorkshopPage/Program.cs`. The descriptions are uploaded in all languages: `description.txt` (English),
`description.ru.txt`, `description.zh.txt` (Simplified Chinese) and six more. A language that is on the page once cannot be removed, so change all of them together. `in-game.gif` goes to the images of the page and replaces its older version. For that the Steam client has to be running, signed in with the same account.
To upload only the descriptions and this GIF, without a new version: `powershell -ExecutionPolicy Bypass -File publish.ps1 -PageOnly`.

## Test without the game

```sh
dotnet run --project tests -c Release
```

This checks the packing on random containers and on a real one, and the game part against the stand-ins in `tests/GameStubs.cs`.

## Credits

The way the mod works with the game's menu and inventory follows
[SmartInventoryArrange](https://github.com/lilibacon/SmartInventoryArrange) ([Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3829206666); MIT, see `THIRD-PARTY-LICENSE.txt`).
The packing algorithm is its own.

## License

[MIT](LICENSE)
