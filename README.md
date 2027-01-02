# Vintage Doctor

A Vintage Story mod that works out what's wrong with your game and your mods, says so in plain words, and fixes
what it can. Other mods can hand it their own checks and fixes.

For Vintage Story 1.22. Drop the zip into your `Mods` folder. It works in a player's game alone, on a server alone,
or on both, which is the most complete.

## Opening it

Press **Ctrl+Shift+D**, or type **/doctor**. (On a server that doesn't have the mod, `.doctor` and the key still open
your own game's half.)

You get a check-up: one card per check.

- **The first line** says how things stand: all is well, or the one thing to do first.
- **Green**: passed. **Grey**: something to know. **Yellow**: may affect play. **Red**: something isn't running
  properly, or could crash.
- Click a card to see what was found, why it happens and what to do.
- A button with green words does a fix there and then, and runs the checks again. The other buttons open a page.
- The four counters at the top hide and show each colour.
- The check-up runs every check each time, and is laid out **by mod**: first a section for the game itself (crashes,
  lag, the Mods folder, the world), then one for each mod with something against it or something to offer, worst
  first, then one card for the mods nothing was found against.
- The list next to *Run checks again* shows one mod's section alone. Each section folds from its heading; a mod's
  section with nothing to look at starts folded.
- Wherever a card or a page speaks of a log, a button opens it in your text editor: *Open client-main.log*, *Open
  server-crash.log*, or *Open the Logs folder* where it is the logs as a whole. (The game's window may stay in front:
  the file is behind it.) A server that is another computer can't offer that; its log's errors are on the doctor's
  own page of them.
- A mod's section holds the buttons that mod added (Vintage-E's *Something is wrong with EMC values*, say). The
  doctor's own are in the game's section: *The game crashed*, *The game is slow or stutters*, *A mod isn't working*,
  *Something broke after I added or updated mods*... Each opens a page that looks into just that.

What your own game found and what the server found are put together under each mod. On a multiplayer server, the
server's findings are shown to its admins only, under "On the server:".

## What it looks at

(In short, with everything the safety check knows: **[docs/what-it-finds.md](docs/what-it-finds.md)**.)

| | |
|---|---|
| **Crashes** | The game's crash reports: when, on what, and which mod the crash points at (the game's own naming, then the doctor's reading of the trace). What the error usually means, and whether that mod has been updated since. Also when the game didn't close properly and left no report. |
| **Start-up** | Mods that threw an error while starting (the game carries on with half the mod), mods left out for a missing or too-old requirement, mods on the Mod DB's block list, mods installed twice, JSON patches that didn't apply, recipes that name things that don't exist. |
| **The log** | Every error and warning of the session: the same message counted once, traced to its mod, explained where the doctor (or the mod itself) knows what it means. A message written hundreds of times is called out, since that alone slows the game. The doctor explains over 80 kinds of the game's own messages (some 280 wordings), each checked against the game's files: missing models, pictures and sounds, broken shaders, creatures without part of their behaviour, damaged saves, a mod's code failing, your game and the server not having the same mods. |
| **Sounds** | The game says little about sounds: a name that leads to no file is only noticed when the sound should play, and a file it can't read is passed over in silence. The doctor goes through every sound the mods' blocks, items and creatures name and every sound file the mods bring (`/doctor sounds`): names that lead to no file, with what was probably meant (the file is a .wav; the game has that sound and the mod forgot `game:`; nothing begins with a name ending in `*`); files the game can't play (Opus or FLAC in an Ogg file, an MP3 renamed to .ogg, a .wav); stereo files used for things with a place in the world, which don't get quieter with distance; and long sounds, which stay in memory whole. |
| **Log deep scan** | Many mods say that something went wrong in an ordinary line of the log, not one marked as an error. The deep scan goes through those lines too, leaves out the ones that mean nothing however they sound ("... not found, creating new one", "0 errors"), and shows the rest under the mod that wrote them (`/doctor deepscan`). |
| **The Mods folder** | Zips that can't be opened, mods zipped inside a folder or inside another zip, zips with `\` in their file names (nothing in them loads on Linux and Mac), source code downloaded instead of a release, `.rar` and `.7z` files, downloads that didn't finish, mods made for a newer game. |
| **Config files** | Files in `ModConfig` that are empty or no longer valid JSON, and whose they are. |
| **Lag** | The server's tick times, your frame rate, what's loaded, memory. **Measure where the time goes** runs the game's own profiler for 20 seconds and shows the time by part of the game and by mod, and names a single place that holds the server up. Where by far the most machines, creatures, dropped items or lights stand together. |
| **Texts with formatting tags out of place** | The game's "Found closing tag" errors (from chat, item descriptions, the handbook) traced to the mod and the text that makes them, by reading every mod's texts the way the game does. |
| **Mods against each other** | Which mods change the game's code, and for every place two of them change: which place, which mods, and what each does there (runs before the game's code, after it, or rewrites it); JSON patches from different mods on the same thing; files that two mods both replace (only one copy is used); recipes with the same ingredients that make different things, and recipes that can never be made because another takes the same things first; the same code library in two mods; mods that say they clash; your mods' versions against the server's. |
| **Mods against themselves** | Blocks and items that name code no loaded mod has (they exist but do nothing); two things added under the same name (only the first exists); files of a mod the game couldn't read; a mod whose blocks and items never arrived; code in a mod that calls itself a content mod (the game leaves it out); a `.dll` in a subfolder (the game refuses the mod); patches for files that are no longer there; mods that ship whole copies of the game's files from an older version; mods with their own copy of a library the game has; mods with code made for an older game that have errors now; things that show a code instead of a name. |
| **What took long when the world loaded** | Each step of the last start with its seconds, each mod's own code timed, its blocks, items, models and textures estimated, and the last ten starts (`/doctor load`) |
| **What mods leave behind** | Creatures and code listeners of a mod's that only ever become more, listeners of machines and creatures that are gone, heaps of one creature on one spot, marks on the map that belong to nobody or are there many times over (`/doctor leaks`). |
| **What else piles up** | Event handlers and creature targets left by blocks and creatures that are gone; handlers, renderers, lights, particle makers and shared stores that only grow; sounds that never stop (the game leaves new ones out at 250); models and textures never given back, with a button that finds out whose; worlds you left that a mod still holds in memory; the same change to the game's code put in place twice; large data kept with players and pieces of land; land kept loaded for good (`/doctor leaks`). |
| **What mods are able to do** | Read from their code without running it: websites, programs, files, loading code, closing the game, logins, rights, hidden (obfuscated) code. A warning for what is rarely innocent, such as running commands other players' games send, or downloading a file and starting a program. Mods in the Mods folder that didn't run are looked at too, and a mod that couldn't be read all the way is said. The doctor starts together with the other mods, so it warns and can't stop a mod from running the first time. No proof that a mod is safe or harmful (`/doctor safety`). |
| **Mods that change** | An update that can do things the version before couldn't, and a mod whose file is another one though its version is the same. Said until you press *I know about this*. |
| **What mods keep in the save** | Every entry with its size and its mod, the ones that are large or grow from session to session; a mod that seems to throw its data away before the closing world is saved; for authors, saved fields that don't start at zero and come back wrong. |
| **Translations** | Texts whose places for values ({0}, {1}) don't fit the English ones, by mod, key and language. |
| **Creative tabs** | Whether your game and the server have the same things in the same places: if not, taking something from a tab gives you something else. |
| **Copies of the world** | Whether the newest one opens, is whole, and isn't much older than the ones before were when the next was made. A button makes a new one. |
| **The world** | Free disk space where it is saved; blocks and items left by mods that are gone, and where the blocks stand in the loaded land; time running at another pace; bag slots in a player's backpack that their game doesn't know of, left by a mod that gave more of them and is gone (the game crashes the first time something goes into one of those bags). |
| **Dimensions** | Which mod keeps which dimension (a separate space of the world under a number), and whether two mods, or a mod and the game, use the same number: they would overwrite each other's land. Land and players in a dimension no mod has said is its own. Numbers a world has no room for (over 1023: the land would be written over another dimension's); notes on 3 to 9 and on high numbers. |
| **Land left over** | How much of the save belongs to dimensions no loaded mod claims, with a button that clears one after a copy of the whole save. A mod that is only switched off counts as gone too, and the card says so. |
| **What each dimension costs** | In a measured run: the time creatures, machines and growing blocks take in each dimension, and how much land is loaded and new there. |
| **Drops and trades** | Blocks, creatures, traders, loot vessels and pans that name something that isn't in the game, by mod. |
| **Damaged light** | Loaded land whose light two parts of the server wrote at the same moment, which would stop the server at the next save. Found every few seconds and before each save, mended at once, and said here with the place. |
| **Stranded players** | A player who is still in a dimension whose mod was taken out of the world, with a button that brings them back to where they went in, or to the world's spawn. |
| **Making new land** | A part of world generation that failed to start, and the mod's file that did it (one structures file without its three parts stops the game placing any structure at all); the errors the game writes for every piece of land it then makes; groups of structures the game can't set up and why (a structure file that isn't there, a block name that only lacks `game:`); structures that name blocks and items that don't exist, and whose blocks a mod's structures are built from; structures placed at a height another mod's file chose; locator maps that can never find anything; story locations that could not be placed, or never can be; plants, ore and trees left out for want of their blocks. **Measure making land** times every step the game and the mods take to make a piece of land, on test land that is thrown away again, and says which mod makes it slow. |
| **A structure in the world** | Look at a block in a ruin: its page says which structure the game placed there, and which mod that structure came with. |
| **Which mod is it?** | A search by halves (`/doctor search`): switches mods off, asks after each start, and ends with the mod, or the two together, that make the trouble. All mods come back at the end, or whenever you stop. Your own world is copied before it is opened without its mods. |
| **When the server stood still** | For five seconds or more: when, how long, and whose code was at work, when that can be told. |
| **The next version of the game** | Which of your mods have a release for it, as the Mod DB says. Asked only when you press the button; the mods' ids are sent, nothing about you. |
| **A mod taken out** | What your world would lose without it, on the mod's own page. |
| **What your mods bring** | Checks, fixes and whole pages that other mods hand the doctor. A mod with a doctor of its own (Vintage-E, for its EMC values) shows it here instead of in a second window. |
| **One thing** | A page for any mod (`/doctor mod carryon`), for the item you hold or the block you look at, and for why something can't be crafted (a recipe only for another class, say). |
| **What changed** | Mods added, updated and removed since last time, and which of them have errors now. |
| **Keys** | Two controls on the same key. |

## What it can fix

- Repack a mod zip the right way (`\` in file names, or the mod one folder down).
- Take a mod out of a zip-inside-a-zip.
- Take a library the game already has out of a mod that brought its own copy.
- Move spare copies of a mod, files that aren't mods and broken downloads out of the Mods folder.
- Move a broken or outdated config file aside so the mod writes a fresh one.
- Switch a mod off from the next start.
- Remove the items lying on the ground when there are hundreds.
- Cut a player's backpack back to the bag slots their game knows of, and give them the extra bags and everything in them.
- Bring a player home who is stranded in a dimension whose mod is gone.
- Clear the land of a dimension whose mod is gone for good out of the save, after a copy of the whole save.
- Move map marks that belong to nobody, or copies of one mark, off the map and into a file.
- Change back what its buttons changed (`/doctor undo`), without writing over anything newer.
- Turn down the graphics settings that cost the most frames.
- Delete the crash reports once you have dealt with them (the game never empties that file itself).
- Whatever other mods offer through the API.

**Nothing else is ever deleted.** Apart from the crash reports, whose button says that it deletes them, files go to
`VintagestoryData/ModData/vintagedoctor/backups/<date and time>/`, from where you can put them back.

## Commands

`/doctor` opens the check-up. Every page is a command too, which is how it works from a server's console:

`/doctor crash`, `perf`, `mods`, `mod <mod id>`, `log [mod id]`, `startup`, `files`, `patches`, `clashes`, `changes`, `world`,
`leaks`, `load`, `safety`, `network`, `sounds`, `deepscan`, `search`, `undo`, `nextgame`, `without <mod id>`,
`item [code]`, `block`, `craft [code]`, `hotkeys`, `bugreport [mod id]`, `api`

`/doctor fix <id> [argument]` does a fix; each fix's command is shown next to it in the console's output.
`.doctor ...` is the same for your own game only.

## A report to post

**Put together a report to post** (or `/doctor bugreport`, or `/doctor bugreport <mod id>` for one mod) gathers
versions, the mod list, the findings, the errors and the latest crash, with addresses, player ids and user folders
taken out. **Copy this page** puts it on the clipboard; it is also saved to
`ModData/vintagedoctor/bug-report-server.txt` (or `-client.txt`).

## Settings

`ModConfig/vintagedoctor.json`:

| | |
|---|---|
| `ServerReportPrivilege` | The privilege a player needs to see the server's half and use its fixes. Default `controlserver`. |
| `TellAdminsOnJoin` | Tell admins in chat when they join if the check-up found a problem or the game crashed last time. Default on. |
| `ScanAtStartup` | Write one line to the server log after start-up with the number of problems and warnings. Default on. |
| `TellOfErrors` | Say in chat when the game's or a mod's code throws an error while the game runs: once for each kind, to admins for the server's side and to you for your own game's. Default on. |
| `GuardLight` | Look at the light of loaded land every five seconds and before each save, and mend what would stop the server. Default on. |
| `IgnoreLogMessages` | Log lines containing any of these are left out of the doctor's pages. |
| `KnownProblems` | Your own explanations for log lines, in the form mods use ([docs/api.md](docs/api.md)). |
| `AllowCommandFixes` | Let fix buttons that mods describe in JSON run a server command (the command is always shown). Default on. |

## For mod authors

Your mod can add its own cards, fixes and pages, and teach the doctor what your log messages mean, with a JSON file
(no code), the event bus (no reference to the doctor) or a few lines of C#. See **[docs/api.md](docs/api.md)** and
the two mods in [`example/`](example).

Does the doctor warn about what your mod is able to do, and the mod is fine? **[docs/genuine-mods.md](docs/genuine-mods.md)** says why that happens and how to fix it.

## What it can't do

- It runs inside a world. If a mod stops the game from getting that far, the doctor can only tell you about it the
  next time a world loads (it reads the crash report then).
- It can't tell why a mod misbehaves when that mod writes nothing to the log and breaks nothing the game notices,
  unless the mod hands the doctor a check of its own.
- Time is only traced to a mod where the game can tell the code apart (things that tick, windows, timers).
- Switching a mod off, and a repacked zip, take effect at the next start of the game.

## Where it comes from

The window, the cards, the fixes and the bug report began as the "EMC doctor" inside
[Vintage-E](https://github.com/Comp-any/Vintage-E), which only looked at Vintage-E itself.

## Building

`build/package.sh` with the .NET 10 SDK and `VINTAGE_STORY` pointing at a 1.22 install. The repository's workflow
does the same against the real server, then starts a server with the mod and lets it examine itself.
