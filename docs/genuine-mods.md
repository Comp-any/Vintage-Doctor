# Your mod is genuine and Vintage Doctor warns about it

This page is for mod authors. Since 1.19.0 the doctor reads what a mod's code is able to do (`/doctor safety`). It can't see what you meant, only
what the code can do, so a good mod can get a yellow card. This page says, for each card, why that happens to genuine mods and how to change the mod so
that the card goes away because the reason for it is gone.

**Don't hide it instead.** Scrambling names, splitting things up or asking for classes by name gets you another card, and makes players trust the
mod less. If your mod really needs what the card describes, keep it, and say so on the mod's page (see [the end](#when-you-really-need-it)).

| The card says | Quick answer |
|---|---|
| [contacts websites and also loads code from outside the mod](#downloadrun) | Put your libraries beside your DLL in the zip, not inside it |
| [downloads files and starts programs in the same part of its code](#fetchrun) | Let the player install the program, or use a library |
| [sends messages to a chat channel whose address is written in its code](#webhook) | Move the address to a settings file, empty by default |
| [runs commands that other players' games send it](#remotecommands) | Send what you mean, not a command |
| [can close the game because of which other mods you have](#closesothers) | Say it in chat or the log instead |
| [can close the game and also handles the game's crash reports](#hidescrash) | Keep the two apart, or drop one |
| [reads logins or passwords and also contacts websites](#sendslogin) | Use the player's UID; rename your own setting |
| [hides its code and also does something risky](#hiddenrisk) | Release it without the obfuscator |
| [hides which system features it uses](#hiddencalls) | Use the class directly |
| [treats one particular player differently...](#oneplayerrights) | Use a privilege |
| [contains a program disguised as another kind of file](#disguised) | Give the file its real ending |
| [has a program or a zip hidden inside another file](#stowaway) | Ship it under its own name, or clean your computer |
| [uses a zip built to trick or overload other programs](#badzip) | Pack it again with an ordinary tool |
| [can make something run every time the computer starts](#autostart) | Take it out |
| [reaches into other programs on the computer](#spies) | Use the game's own keys and functions |
| [tries to change Vintage Doctor](#foolsdoctor) | Report what is wrong, or use the API |
| [overwrites running code in the computer's memory](#rewritescode) | Use Harmony |
| [can change anything in other mods, or the game's list of mods](#changesmods) | Ask for the one class you need by name |
| [couldn't be checked all the way](#partly) | Repack the zip, leave out `.7z` and `.rar` |
| [can do things that the version before couldn't](#changed) | Explain it in the changelog |
| [is a different file than before, though it is still version ...](#changed) | New file, new version number |

## downloadrun

**Contacts websites and also loads code from outside the mod.** The most common one for genuine mods.

*Why a good mod gets it:* the mod uses a library (a music decoder, say), packed **inside** its own DLL as an embedded resource, and loads it with
`Assembly.Load(bytes)` in an `AssemblyResolve` handler. Tools like Costura do that for you. If the mod also uses the internet, this can't be told from a
mod that downloads new code and runs it.

*A real case:* Vintage Computer's radio plays MP3 and Ogg with NLayer and NVorbis. They were packed inside the mod's own file, and the radio uses the
internet, so the card came. Nothing was ever downloaded. Now the libraries are ordinary files in the zip, and the card is gone. The radio works as before.

*The fix:* put the library's DLL next to yours in the zip. The game's loader finds it there.

Before:

```
mymod.zip
  modinfo.json
  MyMod.dll          (with NLayer.dll packed inside)
  assets/
```

After:

```
mymod.zip
  modinfo.json
  MyMod.dll
  NLayer.dll
  NVorbis.dll
  THIRD-PARTY-NOTICES.md
  assets/
```

In the project file:

```xml
<PropertyGroup>
  <!-- copies the packages' DLLs next to yours when you build -->
  <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="NLayer" Version="1.16.0" />
  <!-- take out: <EmbeddedResource Include="libs/NLayer.dll" />, Costura.Fody -->
</ItemGroup>
```

Then:

1. Delete the `AssemblyResolve` handler and the `Assembly.Load(bytes)` in it.
2. Put the DLLs at the **top** of the zip. The game refuses a mod with a `.dll` in a subfolder other than `native/`.
3. Leave out what the game already has (`Newtonsoft.Json`, `0Harmony`, `protobuf-net`, `SkiaSharp`, `cairo-sharp`...): `<Private>false</Private>` on those
   references. Your own copy can clash with the game's.
4. Add the libraries' licences. Most ask for it.
5. Start the game with only your mod and use the part that needs the library.

*If you never packed anything inside,* look at the file the card names. Often it is a library such as `MonoMod.Utils.dll` that came along with Harmony. The game has both already, so leave them out (step 3).

*If you load add-ons of players' own* (scripts, plug-ins): load them from a folder the player fills, never from an address, and say so on the mod's page.
The card stays as long as the mod uses the internet too.

## fetchrun

**Downloads files and starts programs in the same part of its code.**

*Why a good mod gets it:* it fetches a tool such as ffmpeg the first time it is needed, or it updates itself and restarts the game.

*The fix, best first:*

1. **Use a library instead of a program** if there is one (a decoder as a NuGet package), and put it [beside your DLL](#downloadrun).
2. **Let the player install it.** Put the path in your settings, look for the program there, and say in chat where to get it when it is missing. Starting a
   program the player chose gets no card.
3. **If the mod has to fetch it:** ask first and do nothing until the player says yes. Use `https`, one fixed version, and compare the file's SHA-256
   with one written in your mod before you start it. The card stays, and the mod's page should say what is downloaded and from where.

```csharp
using var file = File.OpenRead(path);
if (Convert.ToHexString(SHA256.HashData(file)) != ExpectedSha256) { /* say so, and don't start it */ }
```

If one DLL downloads and another one starts programs, it is only listed and is no warning. The advice is the same.

## webhook

**Sends messages to a chat channel whose address is written in its code.**

*Why a good mod gets it:* crash or usage reports to the author's own Discord, or a server owner's chat bridge with the address typed into the code.

*The fix:* anybody can read the address out of your DLL and write to your channel, so move it out today and delete the old one in Discord. Keep it in a
settings file on the **server**, empty by default, and send nothing while it is empty:

```csharp
var config = api.LoadModConfig<MyConfig>("mymod.json") ?? new MyConfig();   // public string WebhookUrl = "";
api.StoreModConfig(config, "mymod.json");
if (string.IsNullOrWhiteSpace(config.WebhookUrl)) return;
```

For reports to yourself: ask the player first, show what is sent, and leave out names, addresses and folders. The doctor's *Put together a report to post*
does that already, and players can send it to you themselves.

## remotecommands

**Runs commands that other players' games send it.** Take this one seriously: it is a real hole even when you meant well. Players can change their own game
and send any text, and it runs with the rights of whoever receives it.

The doctor follows the text through your code. Trimming it, putting a slash in front, keeping it for later or handing it to another method doesn't change who
chose it. A message that only picks one of your own commands (`case 1: Run("/time set day")`) is no warning. A command kept in your settings file and run when
a message arrives can still get one, as the doctor can't see what the file says.

*The fix:* send what you mean and check it where it arrives.

```csharp
// Before: whoever sends the message decides what the server runs.
void OnMessage(IServerPlayer from, MyMessage m) => sapi.InjectConsole(m.Command);

// After: the message only says what is wanted, and the server decides.
void OnMessage(IServerPlayer from, SetHome m)
{
    if (!from.HasPrivilege(Privilege.chat)) return;
    if (m.Name == null || m.Name.Length > 32) return;
    homes.Set(from.PlayerUID, m.Name, from.Entity.Pos.AsBlockPos);   // the server's own position, not one from the message
}
```

## closesothers

**Can close the game because of which other mods you have.**

*Why a good mod gets it:* it doesn't work with another mod, so it stops the game to prevent damage.

*The fix:* never close the game for that. Switch your own part off, and say why in the log and in chat. You can also have the doctor say it, without any code:
`"conflicts"` in `assets/<your mod id>/config/vintagedoctor.json` ([api.md](api.md)).

```csharp
if (api.ModLoader.IsModEnabled("othermod")) { api.Logger.Warning("[mymod] Doesn't work with Other Mod: my pipes stay off."); return; }
```

## hidescrash

**Can close the game and also handles the game's crash reports.**

*Why a good mod gets it:* it restarts the game after an update, and also collects crash reports to help the player.

*The fix:* drop the part you need less. To help with crashes, only read the report, never change or delete it. If you close the game on purpose, tell the doctor
just before (`vintagedoctor:closing`, [for-agents.md](for-agents.md), 5.5), and the next start doesn't take it for a crash. Tools made for crashes will keep the card.

## sendslogin

**Reads logins or passwords and also contacts websites.**

*Why a good mod gets it:*

- **It reads the game's session key** to tell who a player is. Don't: whoever has that key may be able to act as the player. Use `player.PlayerUID`, and let your
  server hand out a token of its own if a website needs to know the player.
- **Only a name looks like it.** The doctor looks for a few exact names, such as `sessionkey` or `mptoken`, wherever they are in the code. If that is your own
  setting, give it a name that says whose it is (`myWebsiteToken`). That isn't hiding: it is clearer for players too.
- **It names a browser's or another program's password file.** A game mod has no reason to. Take it out.

## hiddenrisk

**Hides its code and also does something risky.** The scan can't be read by anybody in this case, so the doctor can't tell players that the mod is fine.

*The fix:* release it without the obfuscator. Against copying, a licence helps and so does being the one with the next update. If you want to keep the obfuscator,
take out the risky part that the card lists: an obfuscated mod that does nothing risky is only listed.

## hiddencalls

**Hides which system features it uses.**

*Why a good mod gets it:* `Type.GetType("System.Diagnostics.Process")` and the like, from a time when a class wasn't there on every system, or a class name or DLL
kept as base64.

*The fix:* write `Process.Start(...)` or `new HttpClient()` directly. Every .NET the game runs on has them. Looking up classes of the **game or other mods** by name
(`AccessTools.TypeByName("OtherMod.Thing")`) is fine and gets no card.

## oneplayerrights

**Gives one particular player special treatment, in code that gives out rights or runs commands.**

*Why a good mod gets it:* the author's own player UID, left in from testing.

*The fix:* take it out and use a privilege. Server owners then decide who has it, you included.

```csharp
sapi.Permissions.RegisterPrivilege("mymodadmin", "Manage My Mod");
sapi.ChatCommands.Create("mymod").RequiresPrivilege("mymodadmin")...
```

A present for a friend or a supporter's hat is only listed, as long as no rights are near it. A list of UIDs in a settings file isn't noticed at all.

## disguised

**Contains a program disguised as another kind of file.**

*Why a good mod gets it:* a DLL or helper renamed to `.dat`, `.bin` or `.txt`, often because the game refused the `.dll` in a subfolder.

*The fix:* give it its real ending. .NET libraries go at the top of the zip, system libraries in `native/`.

## stowaway

**Has a program or a zip hidden inside another file.** The doctor looks through every file, not only its first bytes, and found a whole program or archive further in: behind the end of a picture, for example.

*Why a good mod gets it:* hardly ever. In 378 mods from the Mod DB there wasn't one. If you packed data into another file on purpose, give it a file of its own.

*If you didn't put it there,* take it seriously. Some harmful programs add themselves to files on the computer they are on. Don't upload anything, scan your computer, and make the mod again from clean files.

## badzip

**Uses a zip built to trick or overload other programs.** The line under the card says what it is:

- *unpacks to ... MB from only ... KB*: more than 200 times its size. Usually a file full of zeros that a build left behind. Take it out.
- *is in the zip twice*: two files under one name, often from a build script that adds to an old zip. Delete the zip before you pack it. Two names that only differ in capitals count too: on Windows one replaces the other.
- *would be unpacked outside the mod's own folder*: the name has `..`, a drive or a `/` at its start. Pack from inside the mod's folder.
- *has invisible characters in its name*, or *has a name that Windows would change* (it ends in a space or a dot): rename the file.
- *extra data comes before the start of the zip*: a self-extracting archive, or two files copied together. Make a plain zip.
- *is bigger than the zip claims*: the zip is damaged or was changed by hand. Pack it again.

## foolsdoctor

**Tries to change Vintage Doctor, which checks your mods.** Your mod patches the doctor's code, sets its fields, or changes files with its name.

*Why a good mod gets it:* to hide a message that is wrong, or to add something to the doctor's pages.

*The fix:* take it out. If the doctor is wrong about your mod, report it and we'll fix the doctor. To add checks, fixes and pages of your own, use the [API](api.md).

## rewritescode

**Overwrites running code in the computer's memory.** Your mod asks where a function is in memory (`GetFunctionPointer`) and writes there.

*Why a good mod gets it:* a home-made way to replace a function of the game, for speed or from an old example.

*The fix:* use Harmony. It works on every system, other mods can see it, and two mods that change one place don't crash each other.

## changesmods

**Can change anything in other mods, or the game's list of mods.** Your mod goes through every type of everything that is loaded and patches, sets or empties what it finds, or reaches
inside the game's mod loader to change its list.

*Why a good mod gets it:* a tool that measures or repairs all mods at once, or a search for a class whose name you weren't sure of.

*The fix:* ask for the one class by its name, and change only that:

```csharp
// Before: every type of every mod is gone through.
foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) foreach (var t in a.GetTypes()) ...

// After
Type t = AccessTools.TypeByName("OtherMod.ThatClass");
if (t != null) harmony.Patch(AccessTools.Method(t, "ThatMethod"), ...);
```

## autostart

**Can make something run every time the computer starts.** No game mod needs this, so take it out. If you have a server tool that should run all the time, make it a separate
download that the owner sets up.

## spies

**Reaches into other programs on the computer.**

*Why a good mod gets it:* a Windows hook to catch keys (`SetWindowsHookEx`).

*The fix:* `capi.Input.RegisterHotKey(...)`. The player can change the key, it works on Linux and Mac too, and it shows up when two mods want the same one.

## partly

**Couldn't be checked all the way.** Part of the zip couldn't be read.

*The fix:* open the zip yourself and look at the file that the card names.

- A `.7z` or `.rar` inside: take it out, or put its files in the zip as they are.
- A file cut short: build again and upload again.
- A zip inside the zip is read, but is mostly left in by accident (old shapes, a copy of the source). Leave it out and the download gets smaller.
- A DLL over 512 MB: that should be a separate download.

## changed

**Can do things that the version before couldn't.** Players see this once after an update, and it goes away when they press *I know about this*. Write in the changelog what is new and why:
"The radio is here. It plays internet stations, so the mod now contacts the station's website."

**Is a different file than before, though it is still version ....** You put a changed file up under the same number. Always raise the version, even for a one-letter fix. Otherwise nobody can tell your fix
from a file that somebody tampered with.

## Say why

Does your mod really need what the doctor found? Put a file called `scan-reasons.json` in your mod, next to `modinfo.json`, and say why:

```json
{
  "web": "Plays the internet radio stations you pick.",
  "programs": "Starts ffmpeg to turn a video into frames. Only when you put a video in the computer."
}
```

Players then see it right where the doctor lists that thing:

> contacts websites or other computers: radio.example. The mod's author says (nobody has checked this): "Plays the internet radio stations you pick."

- **It doesn't take a warning away.** A harmful mod could write a nice reason too, so the card stays yellow and your words stand beside it. To be rid of the card, change what causes it.
- Say what it does, when, and what a player can do about it. One or two sentences: after 400 characters it is cut off. Formatting is taken out.
- `/doctor mod <your mod id>` says when a name is wrong, or when you explain something your mod doesn't do.
- Vintage Auto Update shows the reason too when it holds your mod back.
- Check that your build puts the file in the zip, at the top.

The names, with the warnings in bold:

| Name | The mod... |
|---|---|
| `remotecommands` | **runs commands that other players' games send it** |
| `downloadrun` | **contacts websites and also loads code from outside the mod** |
| `closesothers` | **can close the game because of which other mods you have** |
| `sendslogin` | **reads logins or passwords and also contacts websites** |
| `hiddenrisk` | **hides its code and also does something risky** |
| `spies` | **reaches into other programs on the computer** |
| `disguised` | **contains a program disguised as another kind of file** |
| `oneplayerrights` | **gives one particular player special treatment, in code that gives out rights or runs commands** |
| `hidescrash` | **can close the game and also handles the game's crash reports** |
| `fetchrun` | **downloads files and starts programs in the same part of its code** |
| `autostart` | **can make something run every time the computer starts** |
| `hiddencalls` | **hides which system features it uses** |
| `webhook` | **sends messages to a chat channel whose address is written in its code** |
| `stowaway` | **has a program or a zip hidden inside another file** |
| `badzip` | **uses a zip built to trick or overload other programs** |
| `foolsdoctor` | **tries to change Vintage Doctor, which checks your mods** |
| `rewritescode` | **overwrites running code in the computer's memory** |
| `changesmods` | **can change anything in other mods, or the game's list of mods** |
| `partcommands` | builds commands using messages from other players' games |
| `web` | contacts websites or other computers |
| `server` | opens a port that other computers can connect to |
| `programs` | starts other programs |
| `loadcode` | loads extra code from files or memory while the game runs |
| `packed` | has more code packed inside it |
| `native` | uses system libraries (code that isn't .NET) |
| `login` | reads the game's own login |
| `secrets` | mentions files where browsers or other programs keep passwords |
| `userfolders` | looks up your personal folders, such as Documents or Desktop |
| `closes` | can close the game or other programs |
| `rights` | gives players roles or rights |
| `oneplayer` | contains the ID of one particular player |
| `readscode` | reads the code of mods or programs |
| `crashlogs` | handles the game's crash reports |
| `hidden` | hides its code (it is obfuscated) |
| `hidetool` | was processed by a tool that can hide code, but is still readable |
| `scripts` | comes with programs or scripts |
| `oddaddress` | contains a web address that hides who it belongs to |
| `wrongkind` | has a picture, sound or font file that is really something else |
| `fetchapart` | has one file that downloads things and another that starts programs |
| `loadapart` | loads libraries from the disk, and contacts websites in another part of its code |
| `outsideprogram` | can start programs, and mentions one that isn't in the mod |
| `modfiles` | changes files, and looks up the Mods folder in the same part of its code |
| `savefiles` | changes files, and looks up your worlds folder in the same part of its code |
| `personalfiles` | changes files, and looks up your personal folders in the same part of its code |
| `latecalls` | decides which code to use only while the game runs |
| `files` | writes or deletes files |
| `patchesgame` | changes how the game checks rights, lets players in, loads mods or runs commands |
| `unpatchesall` | removes every mod's changes to the game's code, not only its own |
| `commands` | runs game commands |
| `credstore` | reads logins saved in Windows |
| `unsafedata` | loads saved data in an unsafe way: the data can choose which code runs |
| `scriptengine` | runs scripts in another language |
| `registry` | changes the Windows registry |
| `portmap` | opens a port on the router |
| `playerips` | reads players' internet addresses |
| `identity` | reads the name of this computer or its user |
| `clipboard` | reads what was copied to the clipboard |
| `screen` | takes pictures of the screen |
| `microphone` | uses the microphone |
| `stops` | stops the server or closes the game in the normal way |
| `openslink` | opens links in the browser |

## Lines that are only listed

These are no warnings, and most need nothing. A few are easy to tidy up:

| Listed | Worth doing |
|---|---|
| has more code packed inside it | Put the library [beside your DLL](#downloadrun) |
| contains a web address that hides who it belongs to | Use your own domain or the project's page instead of a bare number or a shortened link |
| can start programs, and mentions one that isn't in the mod | Say on the mod's page where the program comes from |
| has a picture, sound or font file that is really something else | The file is damaged or has the wrong ending: open it, and save it again |
| hides its code | See [hiddenrisk](#hiddenrisk) |
| removes every mod's changes to the game's code | A slip that breaks other mods: write `harmony.UnpatchAll(harmony.Id)` or `harmony.UnpatchAll("mymod")`, never `UnpatchAll()` or `UnpatchAll(null)` |
| loads saved data in an unsafe way: the data can choose which code runs | Leave out `TypeNameHandling`, or never read such data from a player or a website |
| opens a port on the router | Make it a setting that is off, and say so in chat when it happens |
| takes pictures of the screen, uses the microphone, reads players' internet addresses | Say on the mod's page what it is for and where it goes |
| only in ..., which comes with the mod | Nothing: it says that a library does it, not your own code. If you don't use that part, a smaller library may do |

## Look before you release

1. Put the finished **zip** in your `Mods` folder, not the build folder, and start a world.
2. `/doctor mod <your mod id>` shows everything about your mod, `/doctor safety` only this.
3. Without the game: `dotnet run --project tools/ScanMods -- <folder with your zip>` in this repository. Lines with `WARN` are the yellow cards.

## When you really need it

Some mods do need it: an updater, a voice chat, a bridge to Discord. Then:

- Say on the mod's page **what** it does, **why**, **where** it connects to, and what it sends.
- Keep it off until the player or the server's owner switches it on, if that is possible.
- Link the source code. It is the best answer to "is this safe?".

If you think the doctor is wrong about your mod, open an issue at [Comp-any/Vintage-Doctor](https://github.com/Comp-any/Vintage-Doctor/issues) with the mod, its version and the card's text
(*Copy this for a report*).
