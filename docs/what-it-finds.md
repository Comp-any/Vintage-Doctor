# Everything Vintage Doctor can find

For players and server owners. Open the doctor with **Ctrl+Shift+D** or `/doctor`. This page is for version 1.25.0.

| Colour | Means |
|---|---|
| Green | Fine |
| Grey | Something to know |
| Yellow | May affect play, or is worth a look |
| Red | Something isn't running properly, or could crash |

1. [Is a mod safe?](#is-a-mod-safe)
2. [Is something broken or slow?](#is-something-broken-or-slow)
3. [What it can't find](#what-it-cant-find)

## Is a mod safe?

On the page `/doctor safety`. The doctor reads every mod's files without running them, and says what the code is **able** to do. That isn't the same as doing harm: see
[what it can't find](#what-it-cant-find). Is it your own mod? [genuine-mods.md](genuine-mods.md) says how to fix each warning.

### Warnings (yellow)

Rarely innocent. Ask the author, or switch the mod off with the button on the card.

| The mod... | Why it matters |
|---|---|
| **runs commands that other players' games send it** | A player could make an admin's game or the server run any command. |
| **contacts websites and also loads code from outside the mod** | New code could arrive without a new version of the mod. |
| **can close the game because of which other mods you have** | The mod punishes you for having another mod. |
| **reads logins or passwords and also contacts websites** | Your account or saved passwords could be sent away. |
| **hides its code and also does something risky** | Nobody can check what it does, and it does something that should be checked. |
| **reaches into other programs on the computer** | Reading other programs' memory, or every key you press. |
| **contains a program disguised as another kind of file** | A program called `.png`, `.txt` or the like. |
| **gives one particular player special treatment, in code that gives out rights or runs commands** | A back door for one person on your server. |
| **can close the game and also handles the game's crash reports** | A crash could be made to look like something else. |
| **downloads files and starts programs in the same part of its code** | This is how a mod would bring a harmful program onto your computer. |
| **can make something run every time the computer starts** | It would run even when you aren't playing. |
| **hides which system features it uses** | It tries not to be noticed by somebody who reads the mod. |
| **sends messages to a chat channel whose address is written in its code** | What it sends goes to whoever made that channel. |
| **has a program or a zip hidden inside another file** | For example a program behind the end of a picture that looks normal. |
| **uses a zip built to trick or overload other programs** | Zip bombs, `../` names, two files under one name, wrong sizes. |
| **tries to change Vintage Doctor, which checks your mods** | It could make the doctor say that everything is fine. |
| **overwrites running code in the computer's memory** | It changes the game or another mod in a way that is hard to notice. |
| **can change anything in other mods, or the game's list of mods** | It could break other mods, hide itself or fool the doctor. |

Three cards are red, and are seen while the game runs. Then you can't rely on anything else the doctor says:

- **the doctor's mod scanner isn't working properly**: each time, the doctor tries its scanner on a made-up bad mod that it puts together in memory. When the scanner misses it, something has broken the scanner
- **a mod has changed how Vintage Doctor works**
- **a mod is running, but it is missing from the game's list of mods**

The doctor also says when a mod's file was **changed or taken away after the game started**: then it is looking at another file than the one that runs. An updater does that too.

Two more say that the doctor couldn't read or save what it remembers about your mods, so a change could go unnoticed. Four more yellow cards are about the mod's file:

| The card says | Why it matters |
|---|---|
| **The mod couldn't be checked all the way** | Part of it couldn't be read, so nobody knows what is in there. |
| **An update can do things the version before couldn't** | How a mod everybody trusts would turn harmful. Grey when it is something ordinary, such as opening a web page. |
| **It is a different file than before, though the version is the same** | The author swapped it, or something on your computer changed it. |
| **A mod in the Mods folder that didn't run has one of the warnings above** | Look at it before you switch it on. |

The two about changes stay until you press *I know about this*.

### Only listed (grey)

Good mods do these too, so they are no warning. They help you judge: a chisel mod that uses the microphone is odd, a voice chat isn't. Each line says where in the code it is, and names the file
when only a library that comes with the mod does it.

**The internet:** the mod

- contacts websites or other computers
- opens a port that other computers can connect to
- opens a port on the router
- contains a web address that hides who it belongs to
- opens links in the browser
- reads players' internet addresses

**Programs and code:** the mod

- starts other programs
- can start programs, and mentions one that isn't in the mod
- has one file that downloads things and another that starts programs
- loads extra code from files or memory while the game runs
- loads libraries from the disk, and contacts websites in another part of its code
- uses system libraries (code that isn't .NET)
- has more code packed inside it
- comes with programs or scripts
- runs scripts in another language
- decides which code to use only while the game runs
- loads saved data in an unsafe way: the data can choose which code runs

**Files:** the mod

- writes or deletes files
- changes files, and looks up the Mods folder in the same part of its code
- changes files, and looks up your worlds folder in the same part of its code
- changes files, and looks up your personal folders in the same part of its code
- looks up your personal folders, such as Documents or Desktop
- has a picture, sound or font file that is really something else

**Your computer and you:** the mod

- reads the game's own login
- mentions files where browsers or other programs keep passwords
- reads logins saved in Windows
- changes the Windows registry
- reads the name of this computer or its user
- reads what was copied to the clipboard
- takes pictures of the screen
- uses the microphone

**The game and the server:** the mod

- gives players roles or rights
- runs game commands
- builds commands using messages from other players' games
- contains the ID of one particular player
- changes how the game checks rights, lets players in, loads mods or runs commands
- removes every mod's changes to the game's code, not only its own
- stops the server or closes the game in the normal way
- can close the game or other programs
- handles the game's crash reports
- reads the code of mods or programs

**Hiding:** the mod

- hides its code (it is obfuscated)
- was processed by a tool that can hide code, but is still readable

### What the author says

A mod can bring a file `scan-reasons.json` in which its author explains these things. The doctor shows the words beside what it found, marked as unchecked. They never take a
warning away. For authors: [Say why](genuine-mods.md#say-why).

### How it looks

- Files are judged by what is in them, not by their names, and looked through to their end.
- Zips inside a mod, and code packed inside its DLLs, are opened too.
- Large files are read a piece at a time, and zip bombs stop at a limit.
- Mods that come as source code are read as text, which finds a little less.

## Is something broken or slow?

The check-up runs all of this each time. The [README](../README.md#what-it-looks-at) has the details.

| | What it finds |
|---|---|
| **Crashes** | Which mod a crash points at, what the error means, and a game that closed without a report |
| **Start-up** | Mods that failed to start, were left out, are blocked by the game or are there twice |
| **The log** | Every error and warning by mod, over 80 kinds explained in plain words, and trouble that mods only mention in passing |
| **The Mods folder** | Broken, half downloaded or wrongly packed zips, source code instead of a release, mods for a newer game, damaged config files |
| **Lag** | Which mod or place takes the time, what makes new land slow, and when and why the server stood still |
| **Things that pile up** | Creatures, listeners, sounds, models and handlers that only ever become more, and data that grows in the save |
| **Mods against each other** | The same code or files changed by two mods, recipes that clash or can never be made, the same library twice, your mods against the server's |
| **Mods against themselves** | Blocks without their code, missing names, files the game can't read, drops and trades that don't exist, texts that break |
| **Sounds** | Missing sounds, files the game can't play, and ones that don't get quieter with distance |
| **The world** | Blocks and land left by mods that are gone, damaged light, broken or missing backups, little disk space |
| **Dimensions** | Two mods using the same one, land nobody owns, players stuck in one whose mod is gone |
| **Making land** | Structures, ores, plants and story places that fail, and whose file is to blame |
| **What changed** | Mods added, updated or removed since last time, and which of them have errors now |
| **Keys** | Two controls on one key |

It can also help you find a bad mod that nothing points to: `/doctor search` switches off half your mods at a time until one is left.

## What it can't find

- **It can't stop a mod from running the first time.** The doctor starts together with the other mods. Vintage Auto Update looks at a download before it is installed.
- **It can't protect itself for certain.** All mods run in the same program with the same rights. A harmful mod can switch the doctor off, or make it say that everything is fine. The doctor looks for
  that, but a mod made to get past it can. Scan a mod **before** it has ever run: Vintage Auto Update does that with what it downloads.
- **It can't prove that a mod is safe, or that it is harmful.** It sees what code can do, not what its author meant, and somebody who wants to hide something can.
- **Harm done with ordinary game functions:** secret chat commands, a mod that waits for a date, griefing, copied items.
- **Who really made a mod:** copies under a similar name, or an author whose account was taken over.
- **What happens on a website** after a mod has sent something there.
- **The inside of system libraries** (`.dll`, `.so` and `.dylib` files that aren't .NET): it says that they are there and which functions the mod calls.
- **Addresses in settings and other data files:** only those in code are read.
- **Libraries many mods share** can cause a false alarm. Microsoft's TraceEvent is one.

So: get mods from places you trust, keep a copy of your world, and ask when something looks odd.
