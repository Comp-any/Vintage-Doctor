# Changelog

## 1.26.0

- **What took the time when your world loaded.** A new page, `/doctor load` (also a line on the game's part of the check-up), with a bar for each step of the last start, longest first: the server, models, textures, drawing blocks, the handbook and so on.
- **By mod, where that can be measured.** Each mod's own start-up code is timed. What the game did with each mod's blocks, items, models and textures is an estimate, marked with a ~. For mod authors it names the slowest part of each mod.
- **Your last ten starts are remembered**, so you can see whether a new mod made loading slower.
- The page says what it can't tell: finding files, recipes and sounds aren't split by mod.
- A dedicated server shows its own start.
- When one of the doctor's own checks holds the game up for a fifth of a second or more, it notes which one in the debug log.

## 1.25.1

- **A "Mod safety" button at the top of the window.** It opens the page about what your mods' code is able to do, from every page. Before, it was a line at the end of the check-up.
- **No more false alarm about creative tabs.** The doctor said that most tabs differ between your game and the server. It left things with ready-made contents out of the count on the player's side only.
- **The game's version is the one you play.** The doctor showed the version it was built with (1.22.7 in a 1.22.8 game). Its checks of which game version a mod is for went by that too.
- **A needed mod that is only switched off is called that.** The game says it is missing, and its download screen says it is already enabled, over and over. The doctor says to switch it on in the Mod Manager.
- A mod that was left out at every try to load a world has each thing it needs listed once. When it is loaded by now, it isn't listed any more.
- **A crash while a world is loaded as the one before is still closing is explained**, instead of sending you to the game's forum.

## 1.25.0

More of what an antivirus does, on `/doctor safety` and the check-up. It still can't prove that a mod is safe or harmful, and the page says so.

- **When a mod you trusted changes, you hear of it.** The doctor remembers what each mod was able to do and a fingerprint of its file. It says when an update can do things the version before couldn't, and when a mod's file is another one though its version is the same. The card stays until you press **I know about this**. When what it remembered can't be read, it says so and keeps the old file aside.
- **A mod that couldn't be read all the way is never called fine.** Files that couldn't be opened were left out without a word on the check-up. Now there is a yellow card that says which.
- **Large files are read a piece at a time.** DLLs over 48 MB were skipped; now they are read from the disk without filling the memory. So are zips inside a mod's zip, and mods with more than 20,000 files. One file that can't be read no longer keeps the rest from being looked at.
- **New warnings:** downloading a file and starting a program in the same part of the code; making something run every time the computer starts; hiding which system features are used (looked up by name, or by a name stored as encoded text); sending messages to a chat channel whose address is in the code.
- **New in the list of what a mod can do:** changing files while looking up the Mods folder, your worlds or your personal folders; web addresses that are only numbers, paste sites and shortened links; deciding which code to use only while the game runs; writing or deleting files at all.
- **Players see the warnings about the mods on their own computer.** On a server that has the doctor too, they were left to the server, which shows them to its admins only.
- **Mods that didn't run are looked at as well:** everything in the Mods folder, switched off or put there just now, with a button that moves the file away.
- **Sixteen more things a mod can do are listed**, found by comparing what 378 mods from the Mod DB use with what the page said: running game commands, changing how the game checks rights or logs players in, opening a port on the router, the Windows registry and its stored logins, players' internet addresses, the computer's name, the clipboard, pictures of the screen, the microphone, scripts in other languages, removing other mods' changes to the game, and more. Whitelisting and banning count as giving out rights now.
- **Mods that come as source code** are looked at for nearly everything compiled mods are.
- **Code that breaks off in the middle** is said. Before, one byte that is no instruction hid the rest of a method.
- **Fewer false alarms:** stopping a helper program the mod started itself is no longer taken for closing the game, and a mod that only tells the game where its libraries are is no longer taken for one that downloads code.
- **Zip bombs and other tricks with zips** are a warning: a zip that unpacks to hundreds of times its size, files that would land outside the mod's folder, two files under one name, names with invisible characters, extra data before the start of the zip, and wrong sizes. The doctor itself never unpacks more than it can hold: reading `modinfo.json`, translations, looking for damage and its own repairs all stop at a limit now. (The game unpacks mods with code before the doctor starts, so a bomb among them is only found beforehand in a mod that isn't loaded.)
- **It follows what a command is made of.** The doctor traces a command's text through the mod's code: over branches, helper methods, fields and code that waits. A command that comes out of another player's message is now a warning too when it was tidied up, kept for later or handed on first, or only had a slash put in front. Commands that are written in the mod are shown word for word, as in *the command "/autosavenow"*.
- **Mods that go for the doctor itself.** A mod that changes the doctor's code or files is a warning, and one that has changed it while the game runs gets a red card, as it could make the doctor say that everything is fine. The doctor also tries its scanner on a made-up bad mod each time, and says so in red when the scanner misses it. A red card goes to a mod, too, that runs but has been taken off the game's list of mods. When a mod's file was changed or taken away after the game started, the page says that too. Two more warnings: overwriting running code in memory, and going through everything in other mods to change it. This can't be prevented for certain, and [the list of what it can't find](docs/what-it-finds.md#what-it-cant-find) says so.
- **Authors can say why.** A mod can bring a file `scan-reasons.json` with a reason for each thing the doctor finds. It is shown beside the warning as what the author says, and never takes a warning away ([how](docs/genuine-mods.md#say-why)).
- **Clearer texts** for what the scan finds, on the page and in both guides.
- **Hidden inside other files:** every file is looked through to its end, whatever it is called. A program or a zip hidden behind a picture or a sound, or stored as text, is a warning, and its code is looked at like the rest. A picture, sound or font file that is really something else is listed.
- Web addresses that are set aside for tests (`radio.test`, `example.com`) are no longer listed: nobody can own one, and mods that bring their own tests are full of them.
- **Whose code it is:** when only a library that comes with the mod can do a thing, and not the mod's own code, the page names that file.
- **Downloads and programs in different files:** a mod where one DLL downloads files and another starts programs is listed, with both names.
- **Programs that aren't there:** a mod that can start programs and names one that isn't among its files is listed with the program's name.
- System libraries that are loaded while the mod runs are listed too. Until now only those named up front were.
- **A list of everything the doctor can find** ([docs/what-it-finds.md](docs/what-it-finds.md)), and what it can't.
- **A guide for authors of genuine mods** ([docs/genuine-mods.md](docs/genuine-mods.md)): why a good mod can get each warning, and how to change it so that the reason is gone. Each warning has the short answer on its card and a button to the right place in the guide.
- Every warning has a button that switches the mod off.
- The page says that the doctor looks when the mods have already started.

## 1.24.1

- **Recipes that only differ in what a bucket has to hold are no longer called the same.** The game's dough takes flour and a bucket of water. Butchering's blood dough takes flour and a bucket of blood, and Hydrate Or Diedrate's dough a bucket of its own kinds of water. The doctor looked at the bucket and not at what has to be in it, so with either mod installed the check-up said "143 recipe(s) have exactly the same ingredients as another recipe that makes something else". Nothing was wrong with those mods. The doctor now also goes by what a recipe asks a bucket, jug or bowl to hold.
- **`/doctor` typed in a server's console no longer lands in the log as an error** when the page has a curly bracket in it, as the card about a translation that leaves out `{0}` has. The game's log took the page for a text with places to fill in and wrote "Couldn't write to log file, failed formatting" in front of it.
- Both were found by running the doctor on a server with 29 of the Mod DB's most used mods.

## 1.24.0

- **A rare crash that lost the save is caught before it happens.** When two parts of the server write light in the same piece of land at the same moment (a mod that lights land itself, while the game lights a block there), that land is damaged: the server stops the next time it is put away or saved, with "Compressing light mismatch", and the save is lost. The doctor now looks at all loaded land every five seconds and right before each save, mends such land, and says in the check-up where it was.
  - A few blocks there may stay too bright or too dark until something near them changes.
  - It takes a few thousandths of a second, on a big server too. `GuardLight` in `vintagedoctor.json` turns it off.
- The crash itself is explained, for a server that had it before.

## 1.23.0

- **Find the bad mod by halves.** When something is wrong and nothing says which mod it is, `/doctor search` (also on the mods page) switches some of your mods off, asks after each start whether the trouble is still there, and goes on until one mod is left, or two that only make trouble together. The first try is without any mod, so you also learn when it isn't a mod at all. Mods that others need stay on with them.
  - Exactly the mods that were on are switched on again at the end, when you stop halfway, and when the game crashes twice in a row before there is a world. They are written down before anything is switched, in a plain text file too.
  - A world that is opened without some of its mods loses what is in those mods' chests and machines. Use a new world or a copy. If you open your own, the doctor copies it to the Backups folder first, and doesn't let it open when it can't.
  - In single player and on a dedicated server (by its admin, from the console too).
- **When the server stood still.** A second thread notices when the server hangs for five seconds or more and writes down when, for how long, and what can be told of the reason: a mod's code whose turn it was, memory being cleaned up, the world being saved, or the whole computer. The check-up speaks of it only when there is something to do about it; the performance page has all of them.
- **The next version of the game:** a page, from the mods page, that asks the Mod DB which of your mods have a release for it. Only when you press the button, at most twice a day; the mods' ids and the doctor's name and version are sent, nothing else. It is the only thing the doctor ever asks the internet.
- **What would be lost without a mod:** a button on the mod's own page. Its blocks in the loaded land, chests and machines whose contents would be gone for good, creatures, dimensions, entries in the save, and the mods that need it.
- **Changing back what the doctor changed:** `/doctor undo` (also on the page of the Mods folder and config files) lists files its buttons moved or mended, mods switched off and settings, each with a button that changes it back. Nothing is written over: what stands there now goes to the backups folder, and if it is newer than what the doctor left, it asks first.

## 1.22.0

- **The check-up begins with one sentence:** all is well, or the one thing to do first. It is chosen from the cards below it, the worst colour first and among those one you can do something about, so it never calls a game fine that has a red or yellow card.
- **The newest copy of your world is looked at:** whether it opens, whether all of it is there, how old it is. The check-up only speaks of one that is broken, or when copies were made regularly and stopped. `/doctor world` always says how things stand, and has a button that makes a new one. Only read, on a thread of its own, and never the world you play.
- **Places that hold the server up.** The measured run on the performance page now names the place, with its coordinates and dimension, when one spot takes much of every tick. The page also lists where by far the most machines, creatures, dropped items or lights stand together.
- **Recipes that can never be made** because another takes the same things and comes first: one asks for oak planks, another mod's for any planks. Tried in the game's own order, so it is only said where it is so. On the page about crafting a thing too. Recipes with exactly the same ingredients were found already.
- **Where the blocks of mods that are gone stand:** on `/doctor world` a button counts them in the loaded land, each kind with the nearest one. Nothing is replaced.

## 1.21.0

- **Dimension numbers a world has no room for.** A world can keep 0 to 1023. A mod that says it uses a higher one, or land that is loaded under one, is a problem now, with whose land it would be written over: 1024 lands on the normal world. Judged by what a mod says it uses and what is loaded, not by its settings.
- **Notes on numbers that work but could be better:** 3 to 9, which the game may want for itself one day, and those above 255, where sounds, flames and dust are placed coarsely.
- **Land left over from mods that are gone.** The doctor counts the land in the world's save by dimension, on a thread of its own, and says how much belongs to dimensions no loaded mod claims (`/doctor world`). A button clears one. It asks twice, makes a copy of the whole save first and checks it, and clears nothing when it can't; the game's own dimensions, those of loaded mods and any with land loaded since the server started are refused. While a mod is loaded that can keep dimensions and doesn't say which are its own, there is no button at all. **A mod that is only switched off for now counts as gone too:** read the card before you press it.
- **What each dimension costs the server.** The measured run on the performance page now also times creatures, machines, and growing and flowing blocks by the dimension they are in, and says how much land is loaded in each and what isn't in the numbers.
- **Drops, trades and loot that aren't in the game,** by mod: blocks and creatures that should drop something that isn't there, traders' lists, loot vessels, panning. The game's log says some of this without saying whose list it was, and a trader's only once somebody meets the trader.

## 1.20.0

- **Players stranded in a dimension whose mod is gone.** Take a mod with a dimension of its own out of a world, and whoever was inside
  stays there with no way out. The check-up now says who, in which dimension and, when the mod wrote it down, whose it was; a button
  brings them back to where they went in, or to the world's spawn when that isn't known. The player has to be online. Mods write the
  way home into the player's own saved data (`docs/api.md` says how); without it only a dimension nobody claims, with no land where the
  player is, counts.

## 1.19.1

- **Sounds that creatures make at what they do** (wandering, attacking, fleeing) are checked too. Until now only the creature's own list of sounds was, so one named wrongly in a task was simply never heard, and nothing said so. The usual slip is one of the game's sounds without `game:` in front of it: most tasks then look for it among the mod's own sounds. Only the server knows these, so it looks at them even when the player's game does the rest.
- **Copy this for a report** says which mod and version a card is about on that mod's own pages too, those it hands the doctor itself (such as Vintage-E's) included, and which page the card came from. Before, only a card copied from the check-up named the mod's version.

## 1.19.0

- **What mods are able to do.** The doctor reads every mod's code, without running it, and lists what it can do: contact websites (and which), start programs, load code, use code outside .NET, close the game, give out rights, read logins, name one particular player, hide its code. It is on each mod's page and, for all of them, on a page of its own (`/doctor safety`).
- **A warning for what is rarely innocent:**
  - running commands that other players' games send it, the hole the Waypoint Together mods were blocked for;
  - contacting websites and loading code from outside the mod;
  - closing the game because of other mods (after asking which are installed, or after reading their code);
  - closing the game and also handling its crash reports;
  - reading logins or passwords and contacting websites;
  - reaching into other programs, or a program made to look like another kind of file;
  - giving rights or running commands where one particular player is named;
  - hiding its code together with something risky.
- **Obfuscated mods are recognised** by names nobody can read, texts that are only put right while the mod runs, and code that can't be read the normal way. By itself that is only said, not warned about: some authors just don't want to be copied.
- This can't prove that a mod is safe or harmful, and the page says so.

## 1.18.0

- **What piles up.** The game gets slower, or uses more memory, the longer it runs when a mod signs something up and never takes it back. The doctor now looks for more of that, once a minute, and says whose it is (`/doctor leaks`, the check-up and under each mod):
  - **Left behind by a block or creature that is gone:** handlers of the game's events still called for it, and places creatures are still sent to. Certain after two looks, with the place.
  - **More and more of the same:** handlers, things that draw every frame, lights, particle makers and shared stores that only grow for over half an hour, by more than the land that is loaded explains.
  - **Sounds that never stop** (your game): the game leaves new sounds out at 250. The doctor says which ones fill the list.
  - **Models, textures and sounds that were lost without being given back** (your game), from the game's own lines in its debug log. **Find out whose** has the game note for two minutes where each is made, and then names the mod and the method.
  - **Worlds you left that are still in memory** (your game), with the mod's static field that holds them.
  - **The same change to the game's code put in place more than once,** so that it runs twice, by mod and place.
- **What mods keep with players and with pieces of land** in the save: a warning when one player's is over 512 KB or one piece of land's over 128 KB, with whose it is. Land's is also sent to every player who comes near.
- **Land kept loaded for good** is counted, and said when it is more than a spawn needs.

## 1.17.0

Checks for what mods leave behind and what they keep, for any mod. They have a page of their own (`/doctor leaks`), are on the check-up under the mod they are about, and on each mod's own page.

- **Creatures that pile up.** Once a minute the doctor counts the loaded creatures of every mod. When a mod's have only become more for half an hour or longer, while neither players nor loaded land became more, it says how many, of which kinds and where most of them are. Forty or more of one kind within four blocks are said at once.
- **Listeners that pile up.** Mods ask the game to call their code every so often. The doctor counts those requests and warns when a mod asks for more and more without taking any back, and when requests are left over from machines or creatures that are gone, with the method behind them.
- **What each mod keeps in the save**, with its size and whose it is. A warning for one of more than 1 MB, and for one that was bigger at the start of each of the last five sessions.
- **For mod authors: saved fields that don't start at zero.** The game leaves out a 0 or false when it writes a saved class, so a field that starts at 5 and was saved as 0 comes back as 5; a list that starts with entries gets them again. The doctor names those fields, as a note.
- **Map marks nobody owns**, and many copies of one mark on the same spot. A button writes them to the doctor's backups folder, takes them off the map and sends everybody their map again.
- **Translations with other places for values** than the English text: a {0} left out, one too many, or an English text that skips a number. With the mod, the text's key and the language.
- **Data that may be lost when the world closes.** A closing world tells the mods to clear up first and saves after. A mod whose code throws its data away while clearing up, and only stores it when the world is saved, gets a note, which also says that this may be normal for that mod.
- **Creative tabs that differ between your game and the server.** Taking something from a tab only tells the server the place you clicked, so two lists that differ hand out the wrong thing. The doctor compares them when it is on both sides, and says which tab and whose things, and whether they are different things or the same in another order.

## 1.16.0

- **World settings the game only half keeps to.** Some settings say one thing while a part of the game doesn't go by them. The doctor now says so while the world is in the state where it shows:
  - **Coordinates hidden, but the map still shows them.** With coordinates off and the map on, the map's text under the mouse gives the position of any spot, and the list of waypoints gives theirs. The check-up says how to close the gap (turn the map off too) or that nothing needs doing if that is fine with you.
  - **Recipes for one class outside the crafting grid** (on the world page). At the anvil, clay forming and knapping only the player's own game checks the class, and the barrel only when it knows who is using it. The page lists such recipes.
  - **Fire spread off, but lava still sets things alight.** A note on the check-up, not a warning: nothing is wrong, it is only good to know.

## 1.15.0

- **Recipes a mod switched off that still work.** Some mods have a setting that turns some of their recipes off, and do it by marking those recipes as off once the game has loaded them. The crafting grid goes by that mark. The anvil, the barrel, clay forming, knapping, the cooking pot and alloying don't: they go on using every recipe the game has loaded, so the things can still be made there.
  - The check-up on a server now finds such recipes and says whose they are, where each can still be made and what to tell the mod's author. As on every card that isn't a pass, **Copy this for a report** copies it all.
  - A server where nothing is switched off this way says so in the full check-up.

## 1.14.1

- **For Vintage Story 1.22.8.** Nothing in the mod has changed since 1.14.0: this version is there so the Mod DB can list it for 1.22.8. It still works on 1.22.0 and later.

## 1.14.0

- **Bag slots your game doesn't know of.** A mod can give players more bag slots than the game's four (Vintage WoW gives six). Take that mod away and the save still has the extra slots, with the bags in them: the server keeps them, your game knows of four, and the first time the server puts something into a bag (a shift-click from the creative inventory, `/clearinv`) your game is told of a slot it doesn't have and crashes ("Client received server InventoryUpdate for backpack-..., slot 6 but max is 3").
  - The check-up looks at the backpack of every player online and says whose has more bag slots than their game knows of, which bags are in them and how many things are inside, and which mod most likely left them (Vintage WoW's own sacks are marked; otherwise "a mod that is no longer installed").
  - **Fix the bag slots** cuts the backpack back to the slots the game knows of and gives the player the extra bags and everything in them; what doesn't fit is dropped at their feet. The sacks Vintage WoW made for its own slots aren't given back, only what was in them. With the extra slots already gone (Vintage WoW Gen cuts them back too), the button has nothing to do.
  - The crash itself, in your game's crash reports or its log, is explained, with a button for the server's fix.
- The doctor's test run has the real thing: the game's own backpack read from what the game writes for one with six bag slots, found, cut back, and everything in it counted back.

## 1.13.1

- **A server no longer says the game's own sounds are missing.** A server has none of the game's sound files, so the doctor leaves the names of the game's sounds alone there and says so. But a mod can bring a sound of its own under the game's name, and one such file was taken for the game's sounds being there: every sound of the game's that a mod's block, item or creature names was then looked for, not found, and told to that mod as "names N sound(s) that aren't there". On a server with 50 mods, 16 of them got that warning for sounds of the game's, `game:sounds/block/planks` with 23,000 blocks behind it.
  - Only sounds under the game's name that no mod brought count as the game's own now. Seen from a player's game nothing changes: the game's sounds are there, and a name that leads nowhere is still told.
  - On the card of a sound several mods name, the things of the mod the card is under come first.

## 1.13.0

- **Errors thrown while you play are said in chat.** Until now the doctor read the log when you opened it, and once after start-up. A mod whose code threw an error later wrote it to the log and nobody was told: Vintage Doors did exactly that in the seconds a player was joining, and its author found the line by hand. The doctor now follows the log while the game runs, and the first time each kind of error from the game's or a mod's code turns up it says so in chat: which mod, when, what and where ("Vintage Doors ran into an error at 02:01:41: NullReferenceException in VintageDoors.StabilityTie.Apply"), and how to see it.
  - Admins are told of the server's side, and you of your own game's side. Someone who joins later hears once of what happened before they came.
  - Each kind is said once, several new ones go in one line, and there are at most five lines a session. Errors that code didn't throw (a missing texture, a recipe that doesn't fit), errors a mod or the doctor explains as harmless, and lines on your list of messages to ignore are left to the check-up.
  - The setting `TellOfErrors` (on by default) switches it off.
- **A mod's errors on the check-up come with where they were thrown.** The card "X: N kind(s) of errors in the log" showed each error's first line and nothing else. Errors thrown by code now come first on it, each with the top of its trace, so the card's "Copy this for a report" holds what the mod's author needs.

## 1.12.3

- **Code patches on the check-up, by mod.** The card "N mods change the game's code in M places" listed every mod and was repeated in each of their sections. It is in the game's section now, and each mod's own section has a card about that mod alone: how many places it changes, what it does at each, and how many other mods change the same places. Which mods those are, and what they do there, is still on the mod's own page and on the page about all code patches.

## 1.12.2

- **A "Buttons" chip at the top of the window.** Next to the chips that hide the passed checks, the warnings, the problems and the info, it hides every button on the page: the lists of pages, the buttons under a card, a mod's own. What is left is only what was found. Click it again and they are back.
- **Errors while making new land whose record stops short.** The game's record of such an error sometimes leaves out which step threw it (.NET drops what it has built into faster code). Those were shown as a second problem that nobody could be named for. They are now counted with the other errors of the same step and the same cause when all of those come from one place; where that can't be told, the card says so.

## 1.12.1

- **Log deep scan: four more lines that mean nothing.** Tried on a server with 63 mods, the deep scan showed twelve ordinary lines, none of them trouble: Vintage-E's timing of its EMC mapping (one of its steps is called "coverage and missing items"), its count of crafting methods (which its own pages report), its note of compatibility files for mods that aren't installed, and Overhaul Lib's note that it added sharpening to items. They are on the list of lines that mean nothing now, and that server's deep scan is empty.
- **Log deep scan: a word in a file's name doesn't count.** "Full list: .../emc-missing.csv" and "see errors.log" were taken for trouble because of the file's name.

## 1.12.0

- **Sounds are checked** (`/doctor sounds`, and under each mod on the check-up and on its own page). The game says little about sounds: a name that leads to no file is only noticed at the moment the sound should play, and a sound file it can't read is passed over without a word. The doctor now goes through every sound the mods' blocks, items and creatures name, and every sound file the mods bring:
  - **Names that lead to no file**, told to the mod whose block, item or creature names it, with what was probably meant: the file is there as a .wav; the game has a sound of that name and the mod left out `game:`; it is a sound of a mod that isn't installed; nothing begins with a name ending in `*`; a set of sounds has a file missing.
  - **Files the game can't play.** The game plays Ogg Vorbis only. Opus and FLAC also come in files ending in .ogg, and so does a renamed MP3: the doctor reads how each file begins and says what it really is. Files with another ending (.wav, .mp3) are listed too.
  - **Stereo sounds used for things with a place in the world**: they don't get quieter with distance.
  - **Long sounds** (2 MB and more), on the sounds page and the mod's own page: the game unpacks a sound whole and keeps it.
- A dedicated server hasn't the game's own sound files, so the looking is done by your game when it has the doctor. Asked from the server's console, or by a player without the doctor, the server looks at the mods' own sounds and says that it left names of the game's sounds alone.

## 1.11.0

- **Log deep scan.** The doctor looked at the lines of the log that the game marks as errors and warnings. Many mods say that something went wrong in an ordinary line instead ("could not read the config, using the defaults"), and so does the game now and then. The deep scan goes through the ordinary lines too, with two lists: the words that make a line sound like trouble, and the lines that mean nothing however they sound (what every healthy game writes, and anything that only says there was none: "0 errors", "failed to resolve 0 recipes"). What is left is shown under the mod that wrote it, on the check-up, on the mod's own page and on a page of its own (`/doctor deepscan`, or "Log deep scan" among the check-up's questions).
- **Many more of the game's messages explained.** Every error and warning the game itself can write (about 670 wordings in 1.22.7) was gone through, and the doctor now explains over 80 kinds of them in plain words, up from 13: models, pictures and sounds a mod names that aren't there; a stereo sound used where the game needs mono; shaders that don't work; block, item and creature files with mistakes; creatures missing part of their behaviour; things deleted because their mod is gone; damaged land and saves; saving that is too slow; a mod's code failing while it reacts to something; your game and the server not having the same mods; and more.
- **Each of those texts is checked against the game's own files** at every build, so a new game version that words a message differently is noticed instead of silently no longer explained.
- **The game's lines about world generation are no longer listed twice.** They were on their cards under "Making new land" and again among the errors no mod could be named for.
- For mod authors: a known problem's `match` can be a list of texts, so one explanation covers a family of messages (API 5: `KnownProblem.AlsoMatch`), a known problem also explains an ordinary line the deep scan found, and `"harmless"` in your `vintagedoctor.json` lists lines of yours that sound like trouble and mean nothing.

## 1.10.1

- **Delete crash reports.** The latest crash's card (on the check-up and on the crash reports' page) has a button that deletes the crash reports of that side: the file `client-crash.log` on your computer, or `server-crash.log` on the server. The game never empties that file itself, so old crashes stayed on the page for good. It is the one thing the doctor deletes rather than moves aside; the game makes the file again if it crashes.
- A crash after the crash reports were deleted (by the button or by hand) is noticed as a new one, also when the new file is shorter than the old one was.

## 1.10.0

- **Dimensions.** A dimension is a separate space of the world kept under a number, and the game keeps no list of who uses which. The world's page and the check-up now say which mod keeps which, and it is a problem when two mods use the same number (each one's land overwrites the other's) or a mod uses one of the game's own (1 and 2). Land and players in a dimension no mod has said is its own are listed too. Mods say theirs with a public `int[] DimensionsInUse` on a ModSystem, or through the doctor's API (`ClaimDimension`, API 4); Stacked Sky, Vintage Doors, Vintage Pools and Manifold are read as they are.
- **A part of world generation that failed to start.** One mod's `worldgen/structures.json` without all three of its parts (or a `villages.json` without its village types) stops the game placing any structure at all, for every mod, and the game only says "Error during Init worldgen". The doctor now names the mod, the file and the parts it lacks, also before it has happened.
- **Land made with errors.** After such a failure the game writes an error for every piece of land it makes, to a log of its own (`server-worldgen.log`). The doctor reads it: how many, in which step, whose code threw, and whether it follows from the part that failed to start.
- **Groups of structures the game can't set up**, each with why: a structure file that isn't there, a pattern that matches no file, a ground block or a list of rock replacements that doesn't exist. Where a name only lacks `game:` in front (in a mod's file a bare name means the mod's own), it says so.
- **Structures that name blocks and items that don't exist** (the game builds them with holes), by mod, with the mods those blocks would come from. And for a mod's author: structures built with another mod's blocks that the mod doesn't list as needed.
- **Structures placed at a height another file chose.** The game keeps a structure's height offset by its file's name without the mod, and the first to give one wins: a mod's structure with the same file name as one of the game's is sunk as deep as the game's.
- **Files under the game's name.** A structure or structures file that a mod ships in its `assets/game` folder is told to that mod, not to the game.
- **Maps that lead nowhere**: a locator map that looks for a group of structures or a story location nothing makes.
- **Story locations**: those the game could not place in this world (with the command that places one), a mod's story location that can never be placed because what it is to be near doesn't exist or comes later in the list, and one that can't be set up at all, which stops every story location.
- **Plants, ore, rock and trees left out** because the block they name doesn't exist are gathered into one card.
- **Measure making land.** A button on the world's page and the performance page has the game make a piece of test land far from anyone (the way a translocator looks for its other end: nothing is saved or changed), times every step the game and the mods take in it, and shows what a piece of land costs, by mod and by step. A mod whose steps take a fifth of the time or more is a warning.
- **Which structure is this?** The page of the block you look at says which structure the game placed there, its group, and the mod it came with.
- A mod's own page has what is about that mod of all of the above.

## 1.9.1

- **A mod is no longer said to be installed twice when it is one file in a Mods folder that has two names.** If the Mods folder in the game's data folder is a link to another folder the game also looks in (the game's own Mods folder, say), the game looks through one folder twice. The doctor did too, listed every mod as "installed 2 times" with the same file twice, and offered to move "the older one" out, which would have moved the only one (to the doctor's backups; nothing is ever deleted). Folders are now told apart by where they really are, with links followed, and a folder with two names is read once.
- **The doctor says when a Mods folder has two names**, which names they are, and that the game then counts every mod in it twice. What the game writes at start-up about mods being there more than once is sorted the same way: only real spare copies are a warning.
- **"Move the older one(s) out of the Mods folder" can't move the only copy.** Before a copy is moved it is checked that it isn't the copy that stays under another name, and after the move that the copy that stays is still there; otherwise it is put back and the fix says the mod is installed once.
- Mods that sit in the game's own install folder are found by where their folder really is, so they are still pointed out when the data folder's Mods is a link to it.

## 1.9.0

- **Network traffic.** The check-up and the performance page have a card for the network: what the server sends and receives (and for how many players), and what your game receives, averaged over the last minute, with the busiest second and the totals. It warns when the traffic stays over 1.5 MB/s for each player, which slow connections can't keep up with.
- **A network page of its own** (`/doctor network`, or the button on the card): the same with graphs of the last minute and the last ten minutes, sent and received, for the server and for your game.
- **Measure the network.** A button on the network page counts the traffic for 20 seconds, on the server and your game at once, and shows what it is made of: chunks, creatures, changed blocks, block entities by type, and mods' messages by mod (each mod's channel, with a button to its page). A mod that sends most of the traffic gets a warning card with a copy button for its author. The window's status line counts down while it measures, and the page opens again when it is done. It uses the game's own counters; the count by mod is done by two small patches on the server's sending that do nothing between measurements.
- **Graphs for other mods.** A page line can hold `{{graph|values|unit|title}}` (values comma separated, a second line after `;`, unit `bytes` for B/s): the window draws it, the console writes the newest, the average and the top. See docs/api.md.

## 1.8.0

- **A countdown while measuring.** When you press "Measure where the time goes", the window's status line now says what is being measured and how long is left ("Measuring the server: 14 s left", or your game, or both), counting down every half second; the page opens by itself when it is done. The server tells your game its seconds left with each page.
- The measuring card now says which side each button times (your game's frames, or the server's ticks) and that it runs for real seconds, so a lagging or overloaded game fits fewer ticks into it and its slow ticks show up as the time they took.

## 1.7.0

- **Lines that break the chat, and a button that clears it.** The game draws all of a chat tab's lines as one formatted text, so a single line with a tag it never closes (say a mod's message with `<font ...>` and no `</font>`) changes every line after it, and a stray closing tag or `>` makes it write an error each time the chat is drawn, until the line is gone. The check-up now reads the chat's lines on your game and says which ones do this, with **Clear the chat** (the same as typing `.clearchat`) and **Copy the lines**, to send to whoever wrote them.
- **Every card can be copied for a report.** Each card that isn't simply "passed" has a **Copy this for a report** button: the doctor's and the game's versions, the mod the card is under, and the card's lines with what was found, why, and what to do.

## 1.6.2

- **The doctor's own command help caused a formatting error.** The help of `.doctor` and `/doctor` said `mod <id>`, and the game shows command help as formatted text, so it read `<id>` as a tag and wrote "Found closing tag <font> ... but <id> should be closed first" to the log (found by the doctor itself, in a real game). The help and the doctor's other usage texts now write `[mod id]`, and the doctor's texts are checked for this when it is built.
- **Commands' help is checked too.** The formatting-tag card now also looks at every chat command's help, and at texts that open a tag and never close it (harmless alone, an error once the game puts the text inside its own formatting), and names them: "the help of the command .something".

## 1.6.1

- **The check-up's sections are coloured by what is in them,** which is also the order they are in: a mod with a problem has a red heading, one with a warning an orange one, the rest the usual gold. In the list of mods at the top, the same mods are marked [x] and [!].

## 1.6.0

- **A mod that closes the game on purpose can say so.** Vintage Auto Update restarts or quits the game to finish installing updates, and the doctor then reported "The game didn't close properly last time". A mod now tells the doctor just before (`vintagedoctor:closing`, with its name and why), and the next start says "Vintage Auto Update closed the game last time (time), on purpose: restarting to install 3 mod update(s)" as something to know, not a warning. Vintage Auto Update does this from its 0.9.1.
- For mod authors: see "Closing the game on purpose" in [docs/api.md](docs/api.md).

## 1.5.0

Whose texts make the game's "Found closing tag" errors, the doctor always opening at its main page, and folding sections.

- **Formatting tags out of place, and whose they are.** The game reads < and > in texts (chat, item descriptions, tooltips, the handbook) as formatting tags, and writes "Found closing tag char > but no tag was opened at 12..." to the log each time a text has a > on its own or a closing tag that doesn't match. The error never says whose text it was. The doctor now reads every mod's texts the way the game does, matches each error to the text that makes exactly that error, and says so on a card in that mod's section: "Some Mod's texts have formatting tags out of place: 14 error(s) about them in the log this session", with each text's key in the mod's lang file, what is wrong in it and where, and what its author should change. When the same mistake sits at another place (something was put in front of the text) it says "likely". It also reads the debug and chat logs for the text the game showed, when they have it.
- Mods whose texts would make such errors, with none in the log yet, get a card to know; errors no mod's text fits get one card of their own with the text shown and where the whole of it is.
- These errors are no longer counted among the log's other errors "no mod could be named for".
- **The doctor opens at its main page.** When another mod opens the doctor with nothing more said (Vintage-E's Ctrl+H or `/emc diagnose` on its own), the window opens at the check-up, where that mod's section has the button for its pages, instead of at the mod's page. Asked for something in particular (`/emc diagnose machines`), it still opens that.
- **Sections fold.** Each section of the check-up folds and unfolds from its heading (a triangle in front of it). A mod's section with no warnings or problems starts folded, with what is in it after the name ("4 check(s), nothing to look at"); one with something to look at starts open, and so does the game's. The list at the top that shows one mod alone shows it whole. What you fold or unfold stays so while the window is open.
- For mod authors: `vintagedoctor:open` with an empty argument opens the check-up (see [docs/api.md](docs/api.md)).
- Not seen in a real game by the session that made it: the folding in the window, and the window opening at the check-up from Vintage-E's key. The tests run a server, where the pages are checked as text; there the formatting-tag errors were made by the game's own parser and traced to the test mod's texts.

## 1.4.0

Logs open from where the doctor speaks of them, and the page about code patches says who shares what.

- **A button that opens the log, wherever a log is spoken of.** A card or a page that refers to the log has *Open client-main.log* (or *server-main.log* for the world's side of a single-player game); one that refers to crash reports has *Open client-crash.log*; where it is the logs as a whole, or a file that may not exist yet, *Open the Logs folder*. The file opens in whatever your computer opens text files with. The game's window may stay in front of it, and the doctor's window says so when it has opened one.
- That covers the pages of the log, of start-up and of crashes (the button is at the top), the cards for each mod's errors, a mod's page, the list of mods, an item's page, and any card from another mod that names a log by its file.
- In single player, where both sides found the same ("no errors in the log"), the one card has a button for each side's log.
- A server that is another computer can't offer its files to your computer, so its cards have no such button: what is in its log is on the doctor's own page of it, as before.
- **Which mods change the same place in the game's code, and what each does there.** The page about code patches used to say "2 shared with another mod" and leave it at that on the check-up. Now every set of mods that meet gets a card of its own: the mods in its title, and under it each place by name with what each mod does to it (runs before the game's code, runs after it, rewrites it, steps in when it ends or fails). On the check-up the card is in the sections of the mods it names. Two mods rewriting the same piece of code is a warning; the rest is to know.
- A mod's own page lists the places it shares first, each with who else is at it.
- For mod authors: `ctx.LogButton()` (API version 3) puts that button under a finding, `{{folder|logs|<file>|<label>}}` writes it into a line of a page, and a finding that names a log by its file gets it without asking. See [docs/api.md](docs/api.md).
- For whoever works on the doctor: a text that says "log" or "crash report" has to say in one table which file its button opens (`LogTexts` in `src/Checks/Pages.cs`); `tools/check_lang.py` fails until it does, so a new text can't be left without its button.
- Not seen in a real game by the session that made it: the buttons in the window, and the file opening on Windows, Linux and macOS. The tests run a server, where the pages and their buttons are checked as text.

## 1.3.0

The check-up is one page by mod, and nothing on it needs a character the game can't draw.

- **Symbols that showed as empty boxes are gone.** The game draws text with your computer's own default font, and on many computers that font has no arrows, ticks, warning signs or small triangles. The window now draws its own arrow before a line that says what to do and its own triangle on a card that opens, a fix button has green words instead of a hammer, and in chat a page's marks are written `[ok]`, `[!]`, `[x]` and `->`. Whatever a mod hands the doctor gets the same treatment before the game draws it.
- **The check-up lists every check, each time.** There is no second round of "deeper checks" any more, and no button for it. What it used to hold is on the check-up: every mod zip read to its end (off the game's main thread, and each file only once until it changes), patches of two mods on the same thing, things that show a code instead of a name, recipes with the same ingredients, and every mod's own slower checks. A check that found nothing says so, so you can see what was looked at. `/doctor deep` opens the check-up.
- **Laid out by mod.** A section for the game itself (crashes, lag, the Mods folder, the world), then a section for each mod with something against it or something to offer, the ones with problems first, then one card naming the mods nothing was found against. What your game found and what the server found about a mod are together under its heading.
- **Show one mod alone.** Where the deeper checks button was, a list of the mods on the page: pick one and only its section is shown (and counted, and copied).
- **Each mod's errors in the log get a card of their own,** in that mod's section, with a button to all of them.
- **A mod's buttons are in the mod's own section,** not in one list at the bottom: its pages, and one for everything the doctor knows about it. The doctor's own pages are buttons in the game's section.
- For mod authors: `DoctorCheck.Deep` no longer does anything (the field stays, so older mods load); a check runs every time the check-up is opened, so a slow one should remember its answer. Nothing else changes: your findings and your pages move under your mod's heading by themselves. See [docs/api.md](docs/api.md).
- Not seen in a real game by the session that made it: the window's new drawing, the list of mods and the green fix buttons. The tests run a server, where the pages are checked as text.

## 1.2.0

For mods that already have a doctor of their own: they can now hand the whole thing over, so there is one window instead of two. Vintage-E is the first to do it (from its version 1.26.0): with Vintage Doctor installed, its EMC check-up, its pages and its fixes show up here, under "Something is wrong with EMC values". Nothing changes for players who don't have such a mod.

- **A mod's own pages, written by the mod.** A mod can offer whole pages line by line (headings, cards, buttons), opened like any other page and listed among the questions. One page id can be a whole set of pages.
- **Pages and fixes that take a while.** A mod can say "this needs a moment" and deliver its page or its fix's result a few seconds later. The window keeps waiting and says a mod is working on it; from the server console the result is written out when it comes. A mod that never answers leaves a warning instead of a page that hangs.
- **What a mod on your own game knows travels with the request,** so its checks on the server can compare the two sides (is the same version on both, did its data arrive).
- **Cards from mods on the pages about one thing:** an item, the block you look at, why something can't be crafted.
- **A mod can open the doctor's window at its page** from its own key or command.
- A page that only the server (or only your game) has no longer makes the other side answer with the check-up.
- For mod authors: all of it works over the event bus, with no reference to the doctor, and most of it from the C# API too (API version 2). See [docs/api.md](docs/api.md), section 4; the example mod uses every part, and the test run checks it on a real server.

## 1.1.0

The ways mods break themselves and each other. A new page, **Are any mods getting in each other's way?** (`/doctor clashes`), and what matters from it on the check-up.

- **Blocks and items whose code is missing:** a block or item that names code no loaded mod has (its class, its data class or a behaviour) is still in the game, but does nothing (machines don't open, tools don't work). The doctor lists them by mod with the code each needs, and says when it is because the mod's code failed to start.
- **Blocks and items the game refused to add,** which is what happens when two mods, or two files of one mod, add a thing with the same name.
- **Block and item files the game couldn't read,** by mod, and **a mod whose blocks and items never arrived** at all (with the repack button when it is a zip packed with `\`).
- **Code the game leaves out:** a mod with a `.dll` that calls itself a content mod, and a zip with a `.dll` in a subfolder, which the game refuses to load whole.
- **Patches for files that aren't there:** told apart into the harmless kind (a patch for a mod you don't have, which is how mods support each other) and the kind that has stopped working (the game's file or an installed mod's file was renamed or removed).
- **Files replaced by more than one mod:** the game uses one copy and drops the other without a word. Data and shaders are a warning; textures, shapes and sounds a note.
- **Mods that ship whole copies of the game's own files,** and a warning when such a mod was made for an older game: everything the game changed in those files since is undone.
- **Libraries brought along:** a mod with its own copy of a library the game has (Harmony, Newtonsoft.Json...), or the same library in two mods. A warning when the mod has errors, a note when it doesn't, and a fix that takes the game's libraries out of the zip (the original is kept).
- **Recipes with the same ingredients that make different things:** only one of them can ever be crafted. On the clashes page, and on an item's "why can't I craft it" page.
- **Mods with code made for an older game that have errors now:** the ones to update first.
- **Memory that keeps growing:** the doctor notes memory use once a minute and tells "uses a lot" from "uses more every minute".
- **Things without a name** (full check-up): a mod whose blocks and items show a code instead of a name.
- **More errors explained:** a name registered twice, a library made for another system, a damaged code file, a code mod packed the wrong way, two mods with a `.dll` of the same name.
- A mod's own page now says which of the game's files it replaces and which libraries it brings.

## 1.0.0

The first version. The doctor from Vintage-E (its window, its cards, its fixes and its bug report) taken out into a mod of its own that looks at the whole game and every mod, not at EMC.

- **The window (Ctrl+Shift+D, or /doctor):** a check-up of cards, green for passed, yellow for worth a look, red for a problem, grey for information. Click a card for what was found, why, and what to do; green ⚒ buttons do a fix and run the checks again. Under the cards, questions ("The game crashed", "The game is slow", "A mod isn't working"...) open a page for just that.
- **Works on either side or both:** your own game checks its log, crash reports, settings, keys and Mods folder; the server checks its own and the world. In single player you get both. On a server without the mod you still get your own game's half; a server with it answers admins.
- **Crashes:** reads the game's crash reports, names the mod the crash points at (the game's own naming, then the doctor's reading of the trace), says in plain words what the error usually means, and whether that mod has been updated since. Also notices when the game didn't close properly and left no report.
- **Start-up:** mods that threw an error while starting, mods left out for a missing or too-old requirement (with a link to find it), mods on the Mod DB's block list, mods installed twice, JSON patches that didn't apply and recipes that name things that don't exist, each by mod.
- **The log:** every error and warning of the session, the same message counted once, traced to its mod (by its tag, its files, its code in the trace or its name) and explained where the doctor knows the message.
- **The Mods folder and config files:** zips that can't be opened, mods zipped inside a folder or inside another zip, zips with `\` in their file names (which load nothing on Linux and Mac), source code downloaded instead of a release, mods made for a newer game, config files that are empty or broken. Fixes repack a zip the right way, take the inner zip out, move spare copies and broken files aside, and let a mod write its config afresh. Nothing is deleted: everything goes to ModData/vintagedoctor/backups.
- **Lag:** the server's tick times and the game's frame rate, what is loaded, memory, and a measuring button that uses the game's own profiler for 20 seconds and shows where the time went, by part of the game and by mod.
- **Also:** which mods change the game's code and where two change the same place; JSON patches from different mods on the same thing; blocks and items left in the world by mods that are gone; free disk space; keys shared by two controls; your mods' versions against the server's; what changed in the mod list since last time; a page for any mod, block or item; why something can't be crafted.
- **A report to post:** versions, the mod list, the findings, the errors and the latest crash, with addresses, player ids and user folders taken out.
- **For other mods:** an API to hand the doctor checks, fixes, pages and explanations for log messages: a few lines of C#, the event bus (no reference to the doctor), or a JSON file with no code at all. See docs/api.md.
