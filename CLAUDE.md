# Notes for Claude

Vintage Doctor: a Vintage Story mod (C#, .NET 10, game 1.22) that finds out what's wrong with the game and its mods
and fixes what it can. More is in the "vintage story mods" project doc `claude/vintage-doctor.md`.

- **Author in modinfo.json is always "demonic69"**, never comp-any. Never add unknown keys to modinfo.json (the Mod DB
  rejects the release); a Mod DB page number goes in `moddb.json` (`{ "page": N }`) next to it, and the build puts it in the zip.
- **The tests are a mod of their own** (`tests/`, since 2027-01): `tests/src/TestList.cs` lists them, Base's harness (`tools/harness`, synced from Base, as is `modcfg.py`; `base.json` lists what isn't) runs them. None of it is
  in the released zip or DLL (`.github/scripts/build.sh` checks). They are C# and reach what is `internal` (`src/AssemblyInfo.cs`). What the doctor traces to the tests' own code is `vintagedoctortests`, not the doctor.
  `.github/scripts/smoke.sh` has four rounds: alone (a healthy server), `sick`, `linked`, `search`; the last two are scripts that start and kill servers themselves and can't be tests in the harness.
- **They run in a session**, with Base beside this repository: `python3 <Base>/tools/server/try.py . [sick] [only="Sounds|Piles"]` (about 75 s a round), and `<Base>/tools/before-push.py . doctor` for all four (`doctor` stands for the
  three others here; the search alone takes eight minutes, so run it in the background). The few real mods beside the doctor are only there in a build on GitHub.
- `.github/workflows/build.yml` runs the same two scripts. Job logs can't be read from a session, so everything is pushed to the branch `ci-results-<branch>`: the compiler's logs, the zip, and a folder for each round with the
  server's log (`server-logs/`), `selftest/selftest.txt` (every check with its details) and every page as text. Read that branch after a run.
- **It runs on pushes to main, work/** and ci/**.** Work on a `work/...` branch, read its results, then merge into main.
- Base's kit/docs/doctor.md (Comp-any/Base) lists what the doctor finds, for mod authors. A release that adds or changes a check or a fix
  updates that page too, with the new version at its top.
- **Publishing:** bump `version` in modinfo.json and `<Version>` in VintageDoctor.csproj, add a `## <version>` section
  to CHANGELOG.md (it becomes the release notes and the Mod DB changelog), merge to main, then
  `gh workflow run build.yml -R Comp-any/Vintage-Doctor --ref main -f release=true`. Publish every version whose run passes.
- **One run for a release:** a push to main builds by itself and the release run builds again. So let the last commit pushed to main
  (a line of notes will do) say `[skip ci]`, and start only the release run. A push to `ci/scan...` only scans popular mods.
- **Never wait for a build on GitHub** (Base's `kit/docs/house-rules.md`): ask once, at most once a minute, with other work in between. Never an `until` loop on `gh api`, which uses up the account's GitHub limit.
- **Texts** live in `assets/vintagedoctor/lang/en.json`; `python3 tools/check_lang.py` checks every text the code
  uses is there with the right number of `{n}` places. The workflow runs it first.
- **Game internals** the doctor relies on (the crash report's format, the mod loader's messages, the profiler's
  marks, the settings' names) were checked against the game itself for 1.22.7. Check them again before trusting
  them on a new game version (where to look them up is in the "vintage story mods" project's instructions). The content loader's messages (missing classes and behaviours, files it
  can't read, patches without a file, things registered twice) come from the public VSEssentials source and from what
  the sick server really logged: every one has a case in `tests/mods/doctorsick` or `tools/ci_sick_server.py`, so a
  game version that words them differently fails the sick-server test instead of going unnoticed.
- **A new kind of problem gets a sick-server case** (a broken file in `tests/mods/doctorsick`, or a zip made by
  `tools/ci_sick_server.py`) and an assertion in `SelfTest.SickServer` on what the page says. The first run shows what
  the game really writes; read `sick/server-logs/server-main.log` on the results branch before guessing.
- **Characters the game can draw.** The game draws text with the computer's own default font (`defaultFontName` is
  "sans-serif"; only headings and big buttons use Lora, which it brings) and has no second font to fall back on: a
  character the font lacks is an empty box. Arrows, ticks, warning signs, hammers and small triangles can't be
  counted on (the user's Linux has none). `tools/game-font-chars.txt` is what is safe; `tools/check_lang.py` holds the
  lang file and every string in the code to it (`// font-ok: why` on a line lets it be). A report keeps its marks
  (`DoctorReport.OkMark`...): they are what the window, the other side and other mods read. Whatever is handed to the
  game to draw goes through `GameFont.Drawable` (the window's texts, button labels, chat), and the window draws its
  own triangle and arrows (`DrawCheckCard`). `tools/font_chars.py` lists what the game's own font files have.
- **The check-up is by mod** (1.3.0). Each side builds its cards flat, `Pages.BySection` tags every card with the mods
  it is about (`DoctorLine.Section`: tagged with `x.About`, named by a button, or named in its words), and
  `Pages.Arrange` puts the halves together: the game's section, a section per mod with its cards and its own buttons,
  then the mods nothing was found against. The window's list at the top shows one section alone. There is no
  "deeper" round: every check runs every time, so anything slow is done off the main thread or remembered
  (`ZipHealth`, `CountNames`, the patch targets). A check that finds nothing says so on the check-up (`Listed`).
- **A log that is spoken of gets a button that opens it** (1.4.0). `Pages.LogButtons` runs over every finished page:
  a card or line holding one of the doctor's own texts that speak of a log, or naming a log by its file
  (`server-debug.log`), gets `{{folder|logs|<file>|label}}` (the folder for `''`), only where the file is on the
  player's computer (`x.OnPlayersComputer`). Which text opens what is the table `LogTexts` in `src/Checks/Pages.cs`
  ('m' this side's log, 'c' its crash reports, 'f' the folder, '-' nothing); `tools/check_lang.py` fails on a text
  that says "log" or "crash report" and isn't in it. Don't add the button by hand in a check; add the text to the table.
- **Code patches** (`Checks.CodePatches`): one card per set of mods that patch the same method, the methods under it
  with what each mod does there. On the check-up (1.12.3) the card that counts every mod is tagged as the game's, and
  each mod's section gets `PatchesByMod`: that mod's places only, and of the others a number, never a name (a name in
  a card's words files the card under that mod too). The example mod patches `SelfTest.SharedPlace` so the test run has a real shared place.
- **Formatting tags** (1.5.0, `src/Core/TextTags.cs`, `Checks.TextTagsCheck`): `TextTags.Errors` mirrors the game's
  `VtmlParser.Tokenize` and gives its error messages word for word, so an error in the log is matched to the lang
  entry that makes exactly it. The log reader sets those errors aside (`LogScan.TagErrors`). The sick server has the
  real thing: `tests/mods/DoctorCrashy` runs the game's parser on two texts that are also in doctorsick's lang file.
- **New land and dimensions** (1.10.0, `src/Core/WorldGenScan.cs`, `DimensionUse.cs`, `LandWatch.cs`, `src/Checks/ChecksWorldGen.cs`).
  `WorldGenScan` reads every mod's `worldgen/` files the way the game does (GenStructures.LoadStructures, GenStoryStructures.InitWorldGen,
  WorldGenStructure.Init: public source, `anegostudios/vsessentialsmod` and `vssurvivalmod` at the game version's commit) and says what
  the game will trip over; `LogScan` reads the game's own lines about it ("Error during Init worldgen for X", "The following exception
  occurred while initialising structure for worldgen: X"), `WorldGenErrors` the per-chunk errors in `server-worldgen.log`. The sick
  server has one of each (`tests/mods/doctorsick/assets/doctorsick/worldgen/`, and a structure under the game's name in `assets/game`);
  `SelfTest.SickServer` checks that **the game gave up on exactly the groups the file reading names**, so a game version that reads these
  files differently fails there. A file is told to the mod that ships it (`WorldGenSource.Owner`, from the zips' `ForeignAssets`), not
  to the name it goes by. A story location that can't be set up stops them all (no try/catch in the game), a group only itself.
- **Timing land** (`LandWatch`): only for a measured run, timers are swapped into the game's public lists of world generation steps
  (`GetRegisteredWorldGenHandlers`; the game walks them by number) and swapped back. Never leave them in: mods find the game's steps
  in those lists by their class, and an error's trace would have the doctor in it. `InitWorldGenerator` steps are never wrapped (the
  game names the failing class from the step's own target). The test land is made with `PeekChunkColumn` (not saved, not sent).
- **Stranded players** (1.20.0, `src/Checks/ChecksStranded.cs`): the note `dimensions:wayhome` in a player's mod data is written by Base's
  `dimensions` pack (`WayHome.cs`); its layout is public (`docs/api.md`) and must stay readable. No player joins a test run, so moving
  somebody has never been tried.
- **Dimensions looked after** (1.21.0, `src/Checks/ChecksDimensionCare.cs`, `src/Core/SavedLand.cs`, `PlaceWatch.cs`, `MissingDrops.cs`; tests in `tests/src/SelfTestDimensions.cs`). Land is only cleared while no loaded mod is `DimensionUse.Silent` (can make land in dimensions, claims none).
  `SavedLand` counts on its own thread over a read-only connection of its own (made of the same type as the game's, found by name), 4,000 pieces at a time; ten bits of a piece's number are its
  dimension. Clearing: second press with the number the first gave, a copy with the game's own `CreateBackup`, the copy counted against the save, then the game's own `DeleteChunks` on the server's thread
  with `chunkdbthread` paused, 100 pieces at a time, `Refusal` asked again before every slice. The game's store has one connection: never use it for anything while that thread runs.
  **A mod is judged by what it claims and what is loaded, never by its settings:** Base's `dimensions` pack changes a number that can't be, or keeps the dimension shut and claims nothing.
  `PlaceWatch` puts a clock round calls in four of the game's loops for the length of a measured run (transpilers, taken out after); fewer than 8 clocks means the game changed, and the page says it couldn't measure.
  `MissingDrops` reads the lists once; creatures' drops only from the log, because the game takes what it can't find out of the list.
  The sick server has `DoctorLeaky/Numbers.cs` (it only claims 1500, never makes land there) and puts made-up land for 57 to 59 in the save itself.
- **Dimensions**: mods say theirs with `int[] DimensionsInUse` on a ModSystem or `IDoctorApi.ClaimDimension` (API 4); what is loaded
  per dimension comes from `AllLoadedChunks` (a chunk's number divided down to its y, then by 1024), remembered for 20 s.
- **Log deep scan** (1.11.0, `src/Core/LogDeepScan.cs`, `Checks.DeepScan`): `LogScan` keeps the ordinary lines (Notification, Event) that
  sound like trouble (`LogDeepScan.Words`, minus "0 errors"-like lines), `Evidence.Apply` takes out those on the harmless lists
  (`"harmless"` and `"harmlessFromMods"` in any vintagedoctor.json) and matches the rest against the known problems. The user calls
  the two lists the white and the black list. Real modded server logs to tune them with: Vintage-E's result branches
  (`ci-analysis-top50-*`, file `server-main-full.log`; public repo, clone a branch).
- **The first sentence** (1.22.0, `src/Checks/ChecksFirst.cs`): `Pages.FirstThing` reads the arranged check-up's own cards, never anything else, so it can't disagree with them. A button that only measures or looks is in `OnlyLooks`: add
  new ones there. **The check-up must not grow for a healthy game** (the user, 2026-12-30): a new check says nothing there unless a player can act on it; the rest goes on a page. `SelfTestFirst.cs` checks that for 1.22.0's.
- **Copies of the world** (`src/Core/BackupLook.cs`): opened with `immutable=1`, or a copy of a world in WAL mode gets files put next to it. "Overdue" needs a habit (four copies, evenly spaced) and a server that ran long enough.
- **Recipes never reached** (`src/Core/RecipeOrder.cs`): a recipe's exact ingredients are laid out and the game's list is gone through in the grid's order. Recipes in any order, with attributes or a class are left out. Judge a change by
  `alone/selftest/recipes-never-reached.txt` on the results branch. On the check-up only a mod's recipe that lost to another mod or the game.
- **Places** (`src/Checks/ChecksPlaces.cs`): `PlaceWatch.Spots` has the measured time by column of land; the list of crowded places is only counts, and never a warning.
- **Known problems** (`assets/vintagedoctor/config/vintagedoctor.json`): `match` may be a list. **Every text must be one the game can
  write**: `tools/check_known.py <game folder>` looks each up in the game's DLLs (string literals are stored whole as UTF-16) and CI
  fails otherwise. So: no `{0}`/`{name}` places inside a text (a log line never reads like that), and no text that spans a place the
  game fills in. The catalogue of every message the game writes was last gone through for 1.22.7.
- **Sounds** (1.12.0, `src/Core/SoundScan.cs`, `Checks.Sounds`): `SoundSource.Of` takes the names from the loaded blocks (`Block.Sounds`,
  by tool too), items (`HeldSounds`) and creatures (`EntityProperties.Sounds`), the files from the game's asset list plus each loaded
  mod's own zip or folder (`SoundFiles.Of`: the first 64 bytes of every sound file say what it is, `SoundHeader`). `SoundScan.Read`
  resolves a name the way the client does (ClientMain.ResolveSoundPath: a set in `sounds/soundconfig.json`, then a name ending in `*`,
  then name + ".ogg"); the game's own things naming the game's own sounds are never judged, and the game's sounds only where they are
  (a server may have none: the page says so). The game decodes with csvorbis and tells nobody when a file isn't Vorbis
  (OggDecoder.OggToWav). One side does the check (`Checks.SoundsHere`): the player's game when it has the doctor, because a
  dedicated server has none of the game's own sound files (its asset list has soundconfig.json and the mods' sounds, nothing else);
  the server for its console and for players without the doctor. The game's own sounds count as here only when
  there are sounds under the game's name that no mod brought (1.13.1): a mod's `assets/game/sounds/...` file made a
  50-mod server call every game sound missing. Sick case: `doctor-sick-sounds.zip`
  (`tools/ci_sick_server.py`).
  **Creatures' tasks** (1.19.1): `sound` and `finishSound` of a task are only on the server (a player's game gets no server behaviours, in
  single player either), so `Checks.Sounds` on the server looks at those alone (`TaskSoundsNow`) when the player's game does the rest. A name
  without a mod in front is the creature's own mod's in the older tasks (`AiTaskBase`) and the game's in the newer (`AiTaskBaseR`, codes ending
  in `-r`); `SoundSource.TaskKind` tells them apart by the game's list of tasks, and a task built on neither is left alone.
- **A copied card's first line** (1.19.1, `DoctorReport.ReportHead`): the mod is the card's section on the check-up, else `DoctorReport.About`
  (set by `Pages.AboutOf` for a mod's own page and a page a mod hands over), and the page's command follows.
- **Errors while the game runs** (1.13.0, `src/Core/LiveLog.cs`). The check-up only reads the log when it is opened, so an
  error a mod threw and caught during play went unsaid (Vintage Doors' StabilityTick, 2026-12-05). `LiveLog` follows the
  main log every five seconds, off the main thread: it reads what the file gained, takes an entry once it is whole (another
  entry follows it, or the file stopped growing between two looks), and keeps each new kind of exception, read by
  `LogScan` itself so the chat says what the check-up will show. `TellOfErrors` (Server.cs) tells admins of the server's
  log, `TellOfErrorsHere` (Client.cs) the player of their own game's; a line of chat goes through `ChatSafe` (a trace has
  `<` and `>` in it). Not announced: errors without an exception, ones explained at `info`, the owner's ignore list.
  The sick server has the real thing: `DoctorCrashy` throws in a tick of its own and writes it down.
- **Recipes marked as off** (1.15.0, `src/Checks/ChecksRecipes.cs`). The game leaves a recipe that is marked as off in its file out
  while loading, and after that only the crafting grid goes by the mark. So a recipe that is in the anvil's, the barrel's, the clay
  forming, knapping, cooking or alloy list and marked as off was switched off by a mod's code, and is still used there: one card for
  each mod whose recipes they are. The lists are read by name from the game's recipe system, so the doctor still builds against the
  API alone. Sick case: doctorsick's anvil recipe (`recipes/smithing/sickring.json`), marked by DoctorCrashy on its first tick.
- **World settings the game only half keeps to** (1.16.0, `src/Checks/ChecksSettings.cs`, `Checks.HalfKeptSettings`): said only while the
  world is in the state where it shows. Coordinates hidden with the map allowed (the map's text under the mouse and `/waypoint list`
  still give positions; on the check-up too), recipes for one class outside the crafting grid (only the player's own game checks the
  class at the anvil, clay forming and knapping; world page), fire spread off (lava still sets things alight; a note on the check-up
  too, as the user asked). They are
  notes, not faults of a mod, and have no fix button. No sick-server case: the self-test puts the healthy server's world in each
  state for a moment (`HalfKeptSettingsTests`).
- **What mods leave behind** (1.17.0, `src/Checks/ChecksLeaks.cs`; tests in `tests/src/SelfTestLeaks.cs`; sick mod `tests/mods/DoctorLeaky`).
  `LeakWatch` samples once a minute; **a new thing to count is one more `LeakCounter`** in `Counters` (an id, a floor, a growth and a
  method that says whose each one is), then `Judge(id)` in a check. `Judge` only looks at samples: feed it made-up ones in a test. The
  test runs sample twice a second (`SelfTestOnStart`), the sick server judges six seconds. `TickListeners` reads the game's lists of
  listeners by name; what belongs to a block entity or creature isn't judged by growth but by whether its owner is still in the world.
  `SaveData` finds an entry's mod by its name, else by which mod's DLL holds that name; sizes by session are in `save-sizes.json`.
- **What took long when the world loaded** (1.26.0, `src/Core/LoadTimes.cs`, `LoadClocks.cs`, `src/Checks/ChecksLoad.cs`, tests in `tests/src/SelfTestLoad.cs`, pictures `tools/windows/load.cs`). `LoadTimes` reads the steps from the times
  beside the game's own lines in the debug logs (`tools/check_known.py` looks those lines up); `LoadClocks` puts clocks round what the game calls while it loads, from the doctor's `StartPre` until the world runs, then takes every one out.
  One set of clocks for the program: in single player the server starts them and the player's half writes the record. What the game did with a mod's things runs on several threads, so it is only a share of the step: shown with `~`.
  A place that isn't there in a new game version is listed on the page and fails a test. The player's side has only been tried as far as the clocks finding their places.
  The doctor's own check-up after the start holds the server up too (0.7 s on the sick server; the user's big mod list had a 6.6 s tick that ended with it, cause not proven): its time is in the record as the doctor's, and in the debug log ("stood still for").
  Each of the doctor's checks that takes 200 ms or more is named in the debug log (`Checks.Guarded`).
- **What else piles up** (1.18.0, `src/Core/PileWatch.cs`, `src/Checks/ChecksPiles.cs`, `SelfTest.PileTests`; on the same page `/doctor leaks`).
  `PileWatch.Look` once a minute: the event managers' handlers (whose block entity or creature is gone, over two looks), creature targets,
  renderers, lights, particle makers, shared stores, sounds. `LeakLines` reads the game's "is leaking memory, missing call to Dispose"
  lines from client-debug.log; `LeakTrace` has the game note where models and textures are made for a while. **Never switch on
  `RuntimeEnv.DebugSoundDispose`**: with it the game stops itself when the sound system is full. `OldWorlds` keeps weak references to worlds
  that were left and looks for the static field that holds one. `RepeatedPatch`: the same patch method at one place more than once
  (Harmony keeps and runs both; the self-test proves it). `SavedExtras`: mod data with players and land.
  Everything of the player's game here has only been tested with made-up findings.
- **The search for a bad mod** (1.23.0, `src/Core/ModSearch.cs`, `ModSwitches.cs`, `WorldCopy.cs`, `src/Checks/ChecksSearch.cs`). `ModSearch` is logic only and needs nothing of the
  game: `tests/src/SelfTestSearch.cs` runs thousands of made-up searches through it and can be run by itself (those two files and Newtonsoft). Orders that must stay: going on writes the state
  first and switches after; ending switches back first and writes after. `PutBack` takes out every key a mod of the search ever had and touches nothing else. A world is copied in `StartPre`
  of the server, before land is loaded; without a copy the start is called off. When it can't be known who switched a mod, nothing is switched: the page asks. `tools/ci_search_server.sh`
  starts a real server about twenty times for it, with kills, and judges the game's own list of mods that are off (`results/search`). Single player has never been tried by a test.
- **Freezes** (1.23.0, `src/Core/FreezeWatch.cs`): what another thread does can't be read from outside, so whose turn it is comes from the game's lists of tick listeners (each gets its
  time once it is done). Never say more than that. The sick server's `DoctorCrashy.Dawdle` is the case.
- **The doctor's only question to the internet** is `NextGame` (1.23.0), on a button. Keep it that way, or say it in the page's text (`next-sent`) and the changelog.
- **A fix that moves or changes something calls `Undo.Moved` / `SwitchedOff` / `Set`** (1.23.0) once it has worked, or it can't be changed back on `/doctor undo`.
- **Recipes with the same ingredients** (`Checks.RecipeSignature`, 1.24.1): what a recipe asks for includes the ingredient's `RecipeAttributes` and the recipe's own `Attributes`. A bucket's own code decides
  whether it fits and goes by those for what it has to hold (public source: `BlockLiquidContainerBase.MatchesForCrafting` in `anegostudios/vssurvivalmod`); without them the game's dough and a mod's blood dough were one recipe
  with two results, 143 times over with Butchering or Hydrate Or Diedrate. Doctor Sick's `wet-a` and `wet-b` are the case. Found by a run with many real mods: `gh workflow run build.yml --ref main -f extraMods=<Mod DB ids>
  -f resultsBranch=<a branch of its own>`. The Mod DB only gives files marked for the exact `gameVersion`, and a mod whose requirement isn't in the list is left out by the game: add the libraries too.
- **A console command's answer goes through `ForConsole`** (1.24.1, `VintageDoctorSystem.Server.cs`): the game writes it to its log as a text with places for values, so `{` and `}` are written twice. A mod's test that reads the
  reply of `ExecuteUnparsed` with a console caller sees them twice too (`docs/for-agents.md` says so); `last-report-server.txt` has the page as it is. `smoke.sh` fails on "failed formatting" in a server's log.
  What a player without the doctor on their game gets in chat for the same page was not looked at: no player joins a test run.
- **Damaged light** (1.24.0, `src/Shared/LightGuard.cs`, `LightTurn.cs`, `src/Checks/ChecksLight.cs`). Two threads that give one chunk a new brightness at the same moment leave its list one longer than its store, and the game stops
  when it packs or saves that chunk. The guard looks every five seconds and before each save. Its home is Base's pack `dimensions`: change it there, then here. One guard works for a server (`lightguard:by` in the game's shared store), and
  what any mod's guard found is in `lightguard:finds`, as plain text. The known problem's `match` must not be a part of what the guard itself logs.
- **What mods are able to do** (1.19.0, `src/Shared/ModScan.cs`, `src/Core/ModScans.cs`, `src/Checks/ChecksCanDo.cs`, page `/doctor safety`).
  `ModScan` reads the DLLs with System.Reflection.Metadata: nothing of a mod is loaded or run. **It is shared**: its home is
  Base's pack `modscan`, and Vintage Auto Update has it too (holds downloads back). Change all three together, byte for byte the same. Warnings are combinations that are rarely innocent; the rest is
  only listed. Before changing what warns, push the branch as `ci/scan-...`: `scan-popular.yml` scans the Mod DB's 200 most downloaded
  mods and every release of a known bad one (results on `ci-results-scan`), and a warning on a well-known mod is most likely a false alarm.
  Since 1.25.0 a file is read a piece at a time (`Seekable`: over 16 MB by way of a temporary file), and whatever isn't read goes in `Unread`: **never skip anything silently**, the check-up says "couldn't be checked all the way" by it.
  Libraries many mods bring (Newtonsoft.Json, say) are in the game's `Lib` folder: run `tools/ScanMods` over that too before trusting a new warning.
  `ModPrints` (`mod-prints-<side>.json`) remembers abilities and fingerprints; raising `ModScan.Version` makes it start over without calling anything new. Each side speaks for the files on its own computer; don't bring `Mine` back there.
  `ScanTrial` tries the scan on a made-up bad mod and remembers the size of the scan's lists: when a rule its sample relies on is renamed, change `Wanted` too.
  `DoctorGuard` looks for patches on the doctor and on what it scans with. Every mod has the same rights in the game, so it can't be made certain: don't let a text promise that.
  **Anything new in `ModScan.Ids` goes in `docs/what-it-finds.md` too**, in the words of its `can-` text (`tools/check_lang.py` checks).
  **A new warning needs** `can-`, `why-` and `author-` texts and a heading with its id in `docs/genuine-mods.md` (the card's button goes there; `tools/check_lang.py` checks).
  Risky code to find is in `tests/mods/DoctorLeaky/Risky.cs`. Never put a mod's code on a branch here, only names of functions it uses.
- **Closing a world** (`SaveOnClose`): mods' `Dispose` runs first, then the save event is still sent to them. So a mod with **no**
  Dispose loses nothing; one whose Dispose empties what its save code reads does. The check reads both methods' code for that. The
  sick server proves the order at every run (`sick/close-order.txt`, judged).
- **Creative tabs** (`TabPrint`): made the way the game fills its creative inventory (the self-test compares it with the game's own,
  place by place). The player's game sends its fingerprint with the check-up (`DoctorRequestPacket.Tabs`). Stacks with the same code
  but other contents aren't judged: the two sides may write the same contents differently.
  A player's game gets the ready-made stacks as numbers, without the thing each is (`Collectible` is null until the game fills the tabs): look it up, or the
  player's side counts too few and nine tabs "differ" (1.25.1, found by the user; the self-test writes the stacks out and reads them back for it).
- **The game's version** is `RunningGame.Short` / `.Long` (1.25.1), never `GameVersion.ShortGameVersion`: that is a constant, and the compiler writes the version the doctor was built with into it.
- **Fixes move, they don't delete**, with one exception the user asked for (1.10.1): `doctor:delete-crashes` deletes this side's
  crash log (`client-crash.log` / `server-crash.log`). After it `CrashReportsDeleted` resets the remembered size, so the next crash
  counts as new.
- **Window:** `VintageDoctorSystem.Landing` sends another mod's open-request with no argument to the check-up;
  `GuiDialogDoctor.FoldedAtFirst` decides which sections start folded. The chips at the top hide a kind of card each
  (`hidden`); their numbers count the whole page, folded sections included. The last chip, "Buttons" (1.12.2), hides every
  button on the page: drawing goes through `Shown(actions)`, and a line that is only buttons is left out (`LineShown`).
- **Nothing client-side has been seen by a session** (the window, the hotkey, the frame-rate and settings checks):
  CI only runs a server. Say so when reporting, and ask the user to look.
- **A Mods folder with two names** (1.9.1). A player's data folder's Mods can be a link to another folder the game
  also looks in (the game's own Mods folder): the game then looks through one folder twice and logs "Multiple mods
  share the mod ID" for every mod. `FolderScan.Read` tells folders apart by where they really are (`FolderScan.Real`,
  links followed part by part) and reads such a folder once (`SameFolders` says which name was left out);
  `FolderScan.Entry` is what makes two paths the same file (the folder as it really is, plus the name), and is how a
  loaded mod is matched to its file. `Path.GetFullPath` only tidies a path's text and never follows a link, so don't
  compare mod paths with it. `FolderScan.MoveOlderCopies` (the fix `doctor:move-duplicates`) never moves the copy
  that stays. Tested by `SelfTest.LinkedFolders` and, with a real game, by `tools/ci_linked_server.sh` (a third
  server; results in `linked/` on the results branch, `linked/verdict.txt` is judged, `linked/game-says.txt` is what
  the game itself wrote).

